using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/voice-sessions")]
public sealed class VoiceSessionsController(AppDbContext db, ICurrentUser user, ILiveKitProvider liveKit, IRoomService rooms) : ControllerBase
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);

    public sealed record RegisterRequest(string SessionType, Guid ResourceId, string DeviceInstanceId);
    public sealed record TransitionRequest(bool Enabled, long Version, bool PreserveDesired = false, bool ReserveOnly = false);
    public sealed record ReleaseRequest(long Version);

    [HttpPost]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.DeviceInstanceId) || request.DeviceInstanceId.Length > 100) return BadRequest();
        var target = await Resolve(request.SessionType, request.ResourceId, request.DeviceInstanceId, ct);
        if (target is null) return NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({user.UserId.ToString("N")}, 0))", ct);
        var now = DateTime.UtcNow;
        var session = await db.VoiceSessions.FirstOrDefaultAsync(x => x.UserId == user.UserId && x.DeviceInstanceId == request.DeviceInstanceId && x.ResourceId == request.ResourceId, ct);
        if (session is null)
        {
            session = new VoiceSession { UserId = user.UserId, DeviceInstanceId = request.DeviceInstanceId, SessionType = request.SessionType,
                ResourceId = request.ResourceId, LiveKitRoomName = target.Value.Room, ParticipantIdentity = target.Value.Identity,
                Status = "ACTIVE", LeaseExpiresAt = now + Lease, LastHeartbeatAt = now, CreatedAt = now, UpdatedAt = now };
            db.VoiceSessions.Add(session);
        }
        else
        {
            session.SessionType = request.SessionType; session.LiveKitRoomName = target.Value.Room; session.ParticipantIdentity = target.Value.Identity;
            session.Status = "ACTIVE"; session.LeaseExpiresAt = now + Lease; session.LastHeartbeatAt = now; session.UpdatedAt = now; session.Version++;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { sessionId = session.Id, session.Version, session.LeaseExpiresAt, session.SessionType, session.ResourceId });
    }

    [HttpPost("{id:guid}/heartbeat")]
    public async Task<IActionResult> Heartbeat(Guid id, CancellationToken ct)
    {
        var deviceId = Request.Headers["X-Voice-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId)) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({user.UserId.ToString("N")}, 0))", ct);
        var n = await db.VoiceSessions.Where(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId && x.Status == "ACTIVE" && x.LeaseExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastHeartbeatAt, now).SetProperty(x => x.LeaseExpiresAt, now + Lease).SetProperty(x => x.UpdatedAt, now), ct);
        if (n == 0) return Conflict(new { code = "VOICE_SESSION_EXPIRED", message = "Voice session expired; reconcile before reconnecting." });
        var session = await db.VoiceSessions.AsNoTracking().SingleAsync(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId, ct);
        await tx.CommitAsync(ct);
        var restoreAllowed = await CanRestoreAsync(session, ct);
        return Ok(new { sessionId = id, session.LeaseExpiresAt, session.Version, session.Status, restoreAllowed });
    }

    [HttpPost("{id:guid}/microphone")]
    public async Task<IActionResult> Microphone(Guid id, TransitionRequest request, CancellationToken ct)
    {
        var deviceId = Request.Headers["X-Voice-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId)) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        var session = await db.VoiceSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId && x.Status == "ACTIVE" && x.LeaseExpiresAt > DateTime.UtcNow, ct);
        if (session is null) return Conflict(new { code = "VOICE_SESSION_EXPIRED", message = "Voice session is no longer active." });
        if (session.Version != request.Version) return Conflict(new { code = "VOICE_SESSION_VERSION_CONFLICT" });
        if (request.Enabled)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({user.UserId.ToString("N")}, 0))", ct);
            session = await db.VoiceSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId && x.Status == "ACTIVE" && x.LeaseExpiresAt > DateTime.UtcNow, ct);
            if (session is null) return Conflict(new { code = "VOICE_SESSION_EXPIRED" });
            await db.Entry(session).ReloadAsync(ct);
            if (session.Status != "ACTIVE" || session.LeaseExpiresAt <= DateTime.UtcNow) return Conflict(new { code = "VOICE_SESSION_EXPIRED" });
            if (session.Version != request.Version) return Conflict(new { code = "VOICE_SESSION_VERSION_CONFLICT" });
            var now = DateTime.UtcNow;
            var competing = await db.VoiceSessions.AnyAsync(x => x.UserId == user.UserId && x.Id != id && x.Status == "ACTIVE" && x.LeaseExpiresAt > now &&
                (x.MicrophoneEffective || x.SessionType == "PRIVATE"), ct);
            if (competing) return Conflict(new { code = "VOICE_MICROPHONE_CONFLICT", message = "Another active voice session owns the microphone." });
            if (request.ReserveOnly)
            {
                session.MicrophoneDesired = true; session.MicrophoneEffective = false; session.Version++; session.UpdatedAt = now;
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
                return Ok(new { sessionId = id, session.Version, session.MicrophoneEffective, authorized = true });
            }
            var actual = await liveKit.IsUserAudioUnmutedAndVerifyAsync(user.UserId, session.LiveKitRoomName, session.ParticipantIdentity, ct);
            if (actual is null) return Conflict(new { code = "VOICE_MICROPHONE_STATE_UNVERIFIED" });
            if (!actual.Value) return Conflict(new { code = "VOICE_MICROPHONE_NOT_PUBLISHED" });
            session.MicrophoneDesired = true; session.MicrophoneEffective = true; session.Version++; session.UpdatedAt = now;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Ok(new { sessionId = id, session.Version, session.MicrophoneEffective });
        }
        await using var muteTx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({user.UserId.ToString("N")}, 0))", ct);
        session = await db.VoiceSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId && x.Status == "ACTIVE" && x.LeaseExpiresAt > DateTime.UtcNow, ct);
        if (session is null) return Conflict(new { code = "VOICE_SESSION_EXPIRED" });
        await db.Entry(session).ReloadAsync(ct);
        if (session.Status != "ACTIVE" || session.LeaseExpiresAt <= DateTime.UtcNow) return Conflict(new { code = "VOICE_SESSION_EXPIRED" });
        if (session.Version != request.Version) return Conflict(new { code = "VOICE_SESSION_VERSION_CONFLICT" });
        // A mute request succeeds only after LiveKit confirms the actual published tracks are muted.
        if (!request.Enabled && !await liveKit.MuteParticipantAudioAndVerifyAsync(user.UserId, session.LiveKitRoomName, session.ParticipantIdentity, ct))
            return Conflict(new { code = "VOICE_MICROPHONE_MUTE_UNVERIFIED" });
        session.MicrophoneDesired = request.PreserveDesired ? session.MicrophoneDesired : false;
        session.MicrophoneEffective = false; session.Version++; session.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await muteTx.CommitAsync(ct);
        return Ok(new { sessionId = id, session.Version, session.MicrophoneEffective });
    }

    [HttpPost("{id:guid}/release")]
    public async Task<IActionResult> Release(Guid id, ReleaseRequest request, CancellationToken ct)
    {
        var deviceId = Request.Headers["X-Voice-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId)) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({user.UserId.ToString("N")}, 0))", ct);
        var session = await db.VoiceSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId && x.Status == "ACTIVE", ct);
        if (session is null) return NoContent();
        // A delayed unmount from an earlier connection must not release a session that
        // was refreshed or rejoined while the request was in flight.
        if (session.Version != request.Version) return NoContent();
        if (!await liveKit.MuteParticipantAudioAndVerifyAsync(user.UserId, session.LiveKitRoomName, session.ParticipantIdentity, ct)) return Conflict(new { code = "VOICE_MICROPHONE_MUTE_UNVERIFIED" });
        var now = DateTime.UtcNow;
        await db.VoiceSessions.Where(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "RELEASED").SetProperty(x => x.MicrophoneDesired, false).SetProperty(x => x.MicrophoneEffective, false)
                .SetProperty(x => x.LeaseExpiresAt, now).SetProperty(x => x.UpdatedAt, now).SetProperty(x => x.Version, x => x.Version + 1), ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/reconcile")]
    public async Task<IActionResult> Reconcile(Guid id, CancellationToken ct)
    {
        var deviceId = Request.Headers["X-Voice-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId)) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({user.UserId.ToString("N")}, 0))", ct);
        var session = await db.VoiceSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == user.UserId && x.DeviceInstanceId == deviceId, ct);
        if (session is null || session.Status != "ACTIVE" || session.LeaseExpiresAt <= DateTime.UtcNow)
            return Conflict(new { code = "VOICE_SESSION_EXPIRED", message = "This session cannot be restored; join again." });
        var actual = await liveKit.IsUserAudioUnmutedAndVerifyAsync(user.UserId, session.LiveKitRoomName, session.ParticipantIdentity, ct);
        if (actual is null) return Conflict(new { code = "VOICE_MICROPHONE_STATE_UNVERIFIED" });
        if (actual != session.MicrophoneEffective)
        {
            session.MicrophoneEffective = actual.Value;
            if (actual.Value) session.MicrophoneDesired = true;
            session.Version++; session.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Ok(new { sessionId = id, session.Status, session.Version, session.MicrophoneDesired, session.MicrophoneEffective, session.LeaseExpiresAt,
            restoreAllowed = await CanRestoreAsync(session, ct) });
    }

    private async Task<bool> CanRestoreAsync(VoiceSession session, CancellationToken ct)
    {
        if (session.SessionType is not ("COMMUNITY" or "GROUP") || !session.MicrophoneDesired || session.MicrophoneEffective) return false;
        var now = DateTime.UtcNow;
        return !await db.VoiceSessions.AnyAsync(x => x.UserId == session.UserId && x.Id != session.Id && x.Status == "ACTIVE" && x.LeaseExpiresAt > now && x.MicrophoneEffective, ct)
            && !await db.VoiceSessions.AnyAsync(x => x.UserId == session.UserId && x.SessionType == "PRIVATE" && x.Status == "ACTIVE" && x.LeaseExpiresAt > now, ct);
    }

    private async Task<(string Room, string Identity)?> Resolve(string type, Guid resourceId, string deviceId, CancellationToken ct)
    {
        var device = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(deviceId)).AsSpan(0, 8)).ToLowerInvariant();
        if (type == "COMMUNITY")
        {
            var room = await db.Rooms.Where(x => x.Id == resourceId && x.Type == SocialNetwork.Domain.Communities.Enums.RoomType.Voice && x.Status == SocialNetwork.Domain.Communities.Enums.RoomStatus.Active)
                .Select(x => new { x.Id, x.CommunityId }).SingleOrDefaultAsync(ct);
            if (room is null) return null;
            try { await rooms.GetRoomAsync(user.UserId, room.CommunityId, room.Id, ct); }
            catch { return null; }
            return ($"community-{room.CommunityId:N}-voice-{room.Id:N}", $"community-{room.CommunityId:N}-voice-{room.Id:N}-{device}-{user.UserId:N}");
        }
        if (type == "GROUP")
        {
            var call = await db.GroupCalls.Include(x => x.Participants).SingleOrDefaultAsync(x => x.Id == resourceId && x.Status == "ACTIVE" && x.Participants.Any(p => p.UserId == user.UserId && p.LeftAt == null), ct);
            return call is null ? null : (call.LiveKitRoomName, $"group-{call.Id:N}-{device}-{user.UserId:N}");
        }
        if (type == "PRIVATE")
        {
            var call = await db.PrivateCalls.SingleOrDefaultAsync(x => x.Id == resourceId && (x.Status == "CONNECTING" || x.Status == "CONNECTED") && (x.CallerId == user.UserId || x.CalleeId == user.UserId), ct);
            return call is null ? null : (call.LiveKitRoomName, $"call-{call.Id:N}-{device}-{user.UserId:N}");
        }
        return null;
    }
}
