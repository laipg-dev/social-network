using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Services.Calls;

public sealed class VoiceSessionService(
    AppDbContext db,
    ILiveKitProvider liveKit,
    IRoomService rooms,
    ILogger<VoiceSessionService>? logger = null) : IVoiceSessionService
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);

    public async Task<VoiceSessionServiceResult> Register(Guid userId, VoiceSessionRegisterCommand request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.DeviceInstanceId) || request.DeviceInstanceId.Length > 100)
            return new(VoiceSessionResultKind.BadRequest);

        var target = await Resolve(userId, request.SessionType, request.ResourceId, request.DeviceInstanceId, ct);
        if (target is null)
            return new(VoiceSessionResultKind.NotFound);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockUser(userId, ct);
        var now = DateTime.UtcNow;
        var session = await db.VoiceSessions.FirstOrDefaultAsync(x =>
            x.UserId == userId &&
            x.DeviceInstanceId == request.DeviceInstanceId &&
            x.ResourceId == request.ResourceId, ct);
        if (session is null)
        {
            session = new VoiceSession
            {
                UserId = userId,
                DeviceInstanceId = request.DeviceInstanceId,
                SessionType = request.SessionType,
                ResourceId = request.ResourceId,
                LiveKitRoomName = target.Value.Room,
                ParticipantIdentity = target.Value.Identity,
                Status = "ACTIVE",
                LeaseExpiresAt = now + Lease,
                LastHeartbeatAt = now,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.VoiceSessions.Add(session);
        }
        else
        {
            session.SessionType = request.SessionType;
            session.LiveKitRoomName = target.Value.Room;
            session.ParticipantIdentity = target.Value.Identity;
            session.Status = "ACTIVE";
            session.LeaseExpiresAt = now + Lease;
            session.LastHeartbeatAt = now;
            session.UpdatedAt = now;
            session.Version++;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(VoiceSessionResultKind.Ok, new
        {
            sessionId = session.Id,
            session.Version,
            session.LeaseExpiresAt,
            session.SessionType,
            session.ResourceId
        });
    }

    public async Task<VoiceSessionServiceResult> Heartbeat(Guid id, Guid userId, string? deviceId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return new(VoiceSessionResultKind.BadRequest, new { code = "VOICE_DEVICE_ID_REQUIRED" });

        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockUser(userId, ct);
        var count = await db.VoiceSessions
            .Where(x => x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId &&
                x.Status == "ACTIVE" && x.LeaseExpiresAt > now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LastHeartbeatAt, now)
                .SetProperty(x => x.LeaseExpiresAt, now + Lease)
                .SetProperty(x => x.UpdatedAt, now), ct);
        if (count == 0)
            return new(VoiceSessionResultKind.Conflict, new
            {
                code = "VOICE_SESSION_EXPIRED",
                message = "Voice session expired; reconcile before reconnecting."
            });

        var session = await db.VoiceSessions.AsNoTracking()
            .SingleAsync(x => x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId, ct);
        await tx.CommitAsync(ct);
        var restoreAllowed = await CanRestoreAsync(session, ct);
        return new(VoiceSessionResultKind.Ok, new
        {
            sessionId = id,
            session.LeaseExpiresAt,
            session.Version,
            session.Status,
            restoreAllowed
        });
    }

    public async Task<VoiceSessionServiceResult> Microphone(
        Guid id,
        Guid userId,
        string? deviceId,
        VoiceSessionTransitionCommand request,
        CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        var lockWaitMs = 0L;
        var databaseReadMs = 0L;
        var saveMs = 0L;
        var commitMs = 0L;
        var liveKitMs = 0L;
        var outcome = "Unhandled";

        VoiceSessionServiceResult Complete(VoiceSessionResultKind kind, object? body = null)
        {
            outcome = kind.ToString();
            return new(kind, body);
        }

        async Task<T> MeasureDatabaseRead<T>(Func<Task<T>> operation)
        {
            var timer = Stopwatch.StartNew();
            try { return await operation(); }
            finally { databaseReadMs += timer.ElapsedMilliseconds; }
        }

        async Task MeasureDatabaseCommand(Func<Task> operation)
        {
            var timer = Stopwatch.StartNew();
            try { await operation(); }
            finally { databaseReadMs += timer.ElapsedMilliseconds; }
        }

        async Task<T> MeasureLiveKit<T>(Func<Task<T>> operation)
        {
            var timer = Stopwatch.StartNew();
            try { return await operation(); }
            finally { liveKitMs += timer.ElapsedMilliseconds; }
        }

        async Task AcquireLock()
        {
            var timer = Stopwatch.StartNew();
            try { await LockUser(userId, ct); }
            finally { lockWaitMs += timer.ElapsedMilliseconds; }
        }

        try
        {
            if (string.IsNullOrWhiteSpace(deviceId))
                return Complete(VoiceSessionResultKind.BadRequest, new { code = "VOICE_DEVICE_ID_REQUIRED" });

            if (!request.Enabled)
            {
                var released = await MeasureDatabaseRead(() => db.VoiceSessions.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId && x.Status == "RELEASED", ct));
                if (released is not null &&
                    await MeasureLiveKit(() => liveKit.MuteParticipantAudioAndVerifyAsync(userId, released.LiveKitRoomName, released.ParticipantIdentity, ct)))
                {
                    return Complete(VoiceSessionResultKind.Ok, new
                    {
                        sessionId = id,
                        released.Version,
                        released.MicrophoneEffective
                    });
                }
            }

            var session = await MeasureDatabaseRead(() => db.VoiceSessions.SingleOrDefaultAsync(x =>
                x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId &&
                x.Status == "ACTIVE" && x.LeaseExpiresAt > DateTime.UtcNow, ct));
            if (session is null)
                return Complete(VoiceSessionResultKind.Conflict, new
                {
                    code = "VOICE_SESSION_EXPIRED",
                    message = "Voice session is no longer active."
                });
            if (session.Version != request.Version)
                return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_SESSION_VERSION_CONFLICT" });

            if (request.Enabled)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await AcquireLock();
                session = await MeasureDatabaseRead(() => db.VoiceSessions.SingleOrDefaultAsync(x =>
                    x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId &&
                    x.Status == "ACTIVE" && x.LeaseExpiresAt > DateTime.UtcNow, ct));
                if (session is null)
                    return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_SESSION_EXPIRED" });
                await MeasureDatabaseCommand(() => db.Entry(session).ReloadAsync(ct));
                if (session.Status != "ACTIVE" || session.LeaseExpiresAt <= DateTime.UtcNow)
                    return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_SESSION_EXPIRED" });
                if (session.Version != request.Version)
                    return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_SESSION_VERSION_CONFLICT" });

                var now = DateTime.UtcNow;
                var competing = await MeasureDatabaseRead(() => db.VoiceSessions.AnyAsync(x =>
                    x.UserId == userId && x.Id != id && x.Status == "ACTIVE" && x.LeaseExpiresAt > now &&
                    (x.MicrophoneEffective || x.SessionType == "PRIVATE"), ct));
                if (competing)
                    return Complete(VoiceSessionResultKind.Conflict, new
                    {
                        code = "VOICE_MICROPHONE_CONFLICT",
                        message = "Another active voice session owns the microphone."
                    });

                if (request.ReserveOnly)
                {
                    session.MicrophoneDesired = true;
                    session.MicrophoneEffective = false;
                    session.Version++;
                    session.UpdatedAt = now;
                    var saveTimer = Stopwatch.StartNew();
                    try { await db.SaveChangesAsync(ct); }
                    finally { saveMs += saveTimer.ElapsedMilliseconds; }
                    var commitTimer = Stopwatch.StartNew();
                    try { await tx.CommitAsync(ct); }
                    finally { commitMs += commitTimer.ElapsedMilliseconds; }
                    return Complete(VoiceSessionResultKind.Ok, new
                    {
                        sessionId = id,
                        session.Version,
                        session.MicrophoneEffective,
                        authorized = true
                    });
                }

                var actual = await MeasureLiveKit(() => liveKit.IsUserAudioUnmutedAndVerifyAsync(
                    userId, session.LiveKitRoomName, session.ParticipantIdentity, ct));
                if (actual is null)
                    return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_MICROPHONE_STATE_UNVERIFIED" });
                if (!actual.Value)
                    return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_MICROPHONE_NOT_PUBLISHED" });

                session.MicrophoneDesired = true;
                session.MicrophoneEffective = true;
                session.Version++;
                session.UpdatedAt = now;
                var enableSaveTimer = Stopwatch.StartNew();
                try { await db.SaveChangesAsync(ct); }
                finally { saveMs += enableSaveTimer.ElapsedMilliseconds; }
                var enableCommitTimer = Stopwatch.StartNew();
                try { await tx.CommitAsync(ct); }
                finally { commitMs += enableCommitTimer.ElapsedMilliseconds; }
                return Complete(VoiceSessionResultKind.Ok, new { sessionId = id, session.Version, session.MicrophoneEffective });
            }

            await using var muteTx = await db.Database.BeginTransactionAsync(ct);
            await AcquireLock();
            session = await MeasureDatabaseRead(() => db.VoiceSessions.SingleOrDefaultAsync(x =>
                x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId &&
                x.Status == "ACTIVE" && x.LeaseExpiresAt > DateTime.UtcNow, ct));
            if (session is null)
                return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_SESSION_EXPIRED" });
            await MeasureDatabaseCommand(() => db.Entry(session).ReloadAsync(ct));
            if (session.Status != "ACTIVE" || session.LeaseExpiresAt <= DateTime.UtcNow)
                return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_SESSION_EXPIRED" });
            if (session.Version != request.Version)
                return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_SESSION_VERSION_CONFLICT" });
            if (!await MeasureLiveKit(() => liveKit.MuteParticipantAudioAndVerifyAsync(userId, session.LiveKitRoomName, session.ParticipantIdentity, ct)))
                return Complete(VoiceSessionResultKind.Conflict, new { code = "VOICE_MICROPHONE_MUTE_UNVERIFIED" });

            session.MicrophoneDesired = request.PreserveDesired ? session.MicrophoneDesired : false;
            session.MicrophoneEffective = false;
            session.Version++;
            session.UpdatedAt = DateTime.UtcNow;
            var muteSaveTimer = Stopwatch.StartNew();
            try { await db.SaveChangesAsync(ct); }
            finally { saveMs += muteSaveTimer.ElapsedMilliseconds; }
            var muteCommitTimer = Stopwatch.StartNew();
            try { await muteTx.CommitAsync(ct); }
            finally { commitMs += muteCommitTimer.ElapsedMilliseconds; }
            return Complete(VoiceSessionResultKind.Ok, new { sessionId = id, session.Version, session.MicrophoneEffective });
        }
        finally
        {
            logger?.LogInformation(
                "Voice microphone operation completed. SessionId={SessionId} UserId={UserId} Enabled={Enabled} ReserveOnly={ReserveOnly} Outcome={Outcome} LockWaitMs={LockWaitMs} DatabaseReadMs={DatabaseReadMs} LiveKitMs={LiveKitMs} SaveMs={SaveMs} CommitMs={CommitMs} TotalMs={TotalMs}",
                id, userId, request.Enabled, request.ReserveOnly, outcome, lockWaitMs, databaseReadMs, liveKitMs, saveMs, commitMs, total.ElapsedMilliseconds);
        }
    }

    public async Task<VoiceSessionServiceResult> Release(
        Guid id,
        Guid userId,
        string? deviceId,
        VoiceSessionReleaseCommand request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return new(VoiceSessionResultKind.BadRequest, new { code = "VOICE_DEVICE_ID_REQUIRED" });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockUser(userId, ct);
        var session = await db.VoiceSessions.SingleOrDefaultAsync(x =>
            x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId && x.Status == "ACTIVE", ct);
        if (session is null)
            return new(VoiceSessionResultKind.NoContent);
        if (session.Version != request.Version)
            return new(VoiceSessionResultKind.NoContent);
        if (!await liveKit.MuteParticipantAudioAndVerifyAsync(userId, session.LiveKitRoomName, session.ParticipantIdentity, ct))
            return new(VoiceSessionResultKind.Conflict, new { code = "VOICE_MICROPHONE_MUTE_UNVERIFIED" });

        var now = DateTime.UtcNow;
        await db.VoiceSessions.Where(x => x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, "RELEASED")
                .SetProperty(x => x.MicrophoneDesired, false)
                .SetProperty(x => x.MicrophoneEffective, false)
                .SetProperty(x => x.LeaseExpiresAt, now)
                .SetProperty(x => x.UpdatedAt, now)
                .SetProperty(x => x.Version, x => x.Version + 1), ct);
        await tx.CommitAsync(ct);
        return new(VoiceSessionResultKind.NoContent);
    }

    public async Task<VoiceSessionServiceResult> Reconcile(Guid id, Guid userId, string? deviceId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return new(VoiceSessionResultKind.BadRequest, new { code = "VOICE_DEVICE_ID_REQUIRED" });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockUser(userId, ct);
        var session = await db.VoiceSessions.SingleOrDefaultAsync(x =>
            x.Id == id && x.UserId == userId && x.DeviceInstanceId == deviceId, ct);
        if (session is null || session.Status != "ACTIVE" || session.LeaseExpiresAt <= DateTime.UtcNow)
            return new(VoiceSessionResultKind.Conflict, new
            {
                code = "VOICE_SESSION_EXPIRED",
                message = "This session cannot be restored; join again."
            });

        var actual = await liveKit.IsUserAudioUnmutedAndVerifyAsync(
            userId, session.LiveKitRoomName, session.ParticipantIdentity, ct);
        if (actual is null)
            return new(VoiceSessionResultKind.Conflict, new { code = "VOICE_MICROPHONE_STATE_UNVERIFIED" });
        if (actual != session.MicrophoneEffective)
        {
            session.MicrophoneEffective = actual.Value;
            if (actual.Value)
                session.MicrophoneDesired = true;
            session.Version++;
            session.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        var restoreAllowed = await CanRestoreAsync(session, ct);
        return new(VoiceSessionResultKind.Ok, new
        {
            sessionId = id,
            session.Status,
            session.Version,
            session.MicrophoneDesired,
            session.MicrophoneEffective,
            session.LeaseExpiresAt,
            restoreAllowed
        });
    }

    private async Task<bool> CanRestoreAsync(VoiceSession session, CancellationToken ct)
    {
        if (session.SessionType is not ("COMMUNITY" or "GROUP") || !session.MicrophoneDesired || session.MicrophoneEffective)
            return false;
        var now = DateTime.UtcNow;
        return !await db.VoiceSessions.AnyAsync(x =>
                x.UserId == session.UserId && x.Id != session.Id && x.Status == "ACTIVE" &&
                x.LeaseExpiresAt > now && x.MicrophoneEffective, ct)
            && !await db.VoiceSessions.AnyAsync(x =>
                x.UserId == session.UserId && x.SessionType == "PRIVATE" && x.Status == "ACTIVE" &&
                x.LeaseExpiresAt > now, ct);
    }

    private async Task<(string Room, string Identity)?> Resolve(
        Guid userId,
        string type,
        Guid resourceId,
        string deviceId,
        CancellationToken ct)
    {
        var device = Convert.ToHexString(System.Security.Cryptography.SHA256
            .HashData(System.Text.Encoding.UTF8.GetBytes(deviceId)).AsSpan(0, 8)).ToLowerInvariant();
        if (type == "COMMUNITY")
        {
            var room = await db.Rooms
                .Where(x => x.Id == resourceId &&
                    x.Type == SocialNetwork.Domain.Communities.Enums.RoomType.Voice &&
                    x.Status == SocialNetwork.Domain.Communities.Enums.RoomStatus.Active)
                .Select(x => new { x.Id, x.CommunityId })
                .SingleOrDefaultAsync(ct);
            if (room is null)
                return null;
            try
            {
                await rooms.GetRoomAsync(userId, room.CommunityId, room.Id, ct);
            }
            catch
            {
                return null;
            }
            return ($"community-{room.CommunityId:N}-voice-{room.Id:N}",
                $"community-{room.CommunityId:N}-voice-{room.Id:N}-{device}-{userId:N}");
        }
        if (type == "GROUP")
        {
            var call = await db.GroupCalls.Include(x => x.Participants)
                .SingleOrDefaultAsync(x => x.Id == resourceId && x.Status == "ACTIVE" &&
                    x.Participants.Any(p => p.UserId == userId && p.LeftAt == null), ct);
            return call is null ? null : (call.LiveKitRoomName, $"group-{call.Id:N}-{device}-{userId:N}");
        }
        if (type == "PRIVATE")
        {
            var call = await db.PrivateCalls.SingleOrDefaultAsync(x =>
                x.Id == resourceId && (x.Status == "CONNECTING" || x.Status == "CONNECTED") &&
                (x.CallerId == userId || x.CalleeId == userId), ct);
            return call is null ? null : (call.LiveKitRoomName, $"call-{call.Id:N}-{device}-{userId:N}");
        }
        return null;
    }

    private Task LockUser(Guid userId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({userId.ToString("N")}, 0))", ct);
}
