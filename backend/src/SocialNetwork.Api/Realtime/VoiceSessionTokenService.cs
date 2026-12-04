using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Realtime;

public interface IVoiceSessionTokenService
{
    Task<VoiceSessionTokenResult> RegisterAndIssueAsync(Guid userId, string deviceId, string type, Guid resourceId, string room, Guid? callId, CancellationToken ct);
}

public sealed record VoiceSessionTokenResult(object? Access, string? FailureCode)
{
    public static VoiceSessionTokenResult Success(object access) => new(access, null);
    public static VoiceSessionTokenResult Failure(string code) => new(null, code);
}

/// <summary>Serializes microphone grants per user and binds each grant to a persisted device lease.</summary>
public sealed class VoiceSessionTokenService(AppDbContext db, ILiveKitProvider liveKit) : IVoiceSessionTokenService
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);

    public async Task<VoiceSessionTokenResult> RegisterAndIssueAsync(Guid userId, string deviceId, string type, Guid resourceId,
        string room, Guid? callId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || deviceId.Length > 100) throw new ArgumentException("A valid voice device identifier is required.", nameof(deviceId));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({userId.ToString("N")}, 0))", ct);

        var stillAuthorized = type switch
        {
            "GROUP" => await db.GroupCalls.AnyAsync(c => c.Id == resourceId && c.Status == "ACTIVE" && c.Participants.Any(p => p.UserId == userId && p.LeftAt == null), ct),
            "PRIVATE" => await db.PrivateCalls.AnyAsync(c => c.Id == resourceId && (c.Status == "CONNECTING" || c.Status == "CONNECTED") && (c.CallerId == userId || c.CalleeId == userId), ct),
            "COMMUNITY" => await db.Rooms.AnyAsync(r => r.Id == resourceId && r.Type == SocialNetwork.Domain.Communities.Enums.RoomType.Voice && r.Status == SocialNetwork.Domain.Communities.Enums.RoomStatus.Active, ct),
            _ => false,
        };
        if (!stillAuthorized) return VoiceSessionTokenResult.Failure("VOICE_SESSION_RESOURCE_UNAVAILABLE");

        var now = DateTime.UtcNow;
        var sessions = await db.VoiceSessions.Where(s => s.UserId == userId && s.Status == "ACTIVE" && s.LeaseExpiresAt > now).ToListAsync(ct);
        foreach (var active in sessions)
        {
            if (active.MicrophoneEffective && !await liveKit.MuteParticipantAudioAndVerifyAsync(userId, active.LiveKitRoomName, active.ParticipantIdentity, ct))
                return VoiceSessionTokenResult.Failure("VOICE_MICROPHONE_MUTE_UNVERIFIED");
        }
        // Verify any microphone tracks LiveKit reports, including tracks missing coordinator records.
        if (!await liveKit.MuteUserAudioAndVerifyAsync(userId, ct)) return VoiceSessionTokenResult.Failure("VOICE_MICROPHONE_MUTE_UNVERIFIED");
        foreach (var active in sessions)
        {
            active.MicrophoneEffective = false;
            active.UpdatedAt = now;
            active.Version++;
        }

        var session = await db.VoiceSessions.SingleOrDefaultAsync(s => s.UserId == userId && s.DeviceInstanceId == deviceId && s.ResourceId == resourceId, ct);
        var deviceSuffix = DeviceSuffix(deviceId);
        var identity = type == "COMMUNITY"
            ? $"community-{(await db.Rooms.Where(r => r.Id == resourceId).Select(r => r.CommunityId).SingleAsync(ct)):N}-voice-{resourceId:N}-{deviceSuffix}-{userId:N}"
            : type == "GROUP" ? $"group-{resourceId:N}-{deviceSuffix}-{userId:N}" : $"call-{resourceId:N}-{deviceSuffix}-{userId:N}";
        if (session is null)
        {
            session = new VoiceSession { UserId = userId, DeviceInstanceId = deviceId, SessionType = type,
                ResourceId = resourceId, LiveKitRoomName = room, ParticipantIdentity = identity,
                Status = "ACTIVE", LeaseExpiresAt = now + Lease, LastHeartbeatAt = now, CreatedAt = now, UpdatedAt = now };
            db.VoiceSessions.Add(session);
        }
        else
        {
            session.LiveKitRoomName = room; session.ParticipantIdentity = identity; session.Status = "ACTIVE";
            session.LeaseExpiresAt = now + Lease; session.LastHeartbeatAt = now; session.UpdatedAt = now;
            session.MicrophoneEffective = false; session.Version++;
        }
        await db.SaveChangesAsync(ct);
        var access = await liveKit.CreateOrGetParticipantAccessAsync(room, userId, identity, callId, ct);
        await tx.CommitAsync(ct);
        var token = JsonSerializer.SerializeToElement(access);
        return VoiceSessionTokenResult.Success(new { callId, room = token.GetProperty("room").GetString(), liveKitUrl = token.GetProperty("liveKitUrl").GetString(),
            token = token.GetProperty("token").GetString(), tokenExpiresAt = token.GetProperty("tokenExpiresAt").GetDateTimeOffset(),
            sessionId = session.Id, session.Version, leaseExpiresAt = session.LeaseExpiresAt, deviceInstanceId = session.DeviceInstanceId });
    }

    private static string DeviceSuffix(string deviceId)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(deviceId));
        return Convert.ToHexString(bytes.AsSpan(0, 8)).ToLowerInvariant();
    }

}
