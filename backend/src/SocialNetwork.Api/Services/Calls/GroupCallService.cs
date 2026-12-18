using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Services.Calls;

public sealed class GroupCallService(
    AppDbContext db,
    IVoiceSessionTokenService voiceSessions,
    IHubContext<RealtimeHub> hub) : IGroupCallService
{
    public async Task<GroupCallServiceResult> Start(Guid groupId, Guid userId, string? deviceId, CancellationToken ct)
    {
        if (!ValidDeviceId(deviceId))
            return new(GroupCallResultKind.BadRequest, new { code = "VOICE_DEVICE_ID_REQUIRED" });

        if (!await IsMember(groupId, userId, ct))
            return new(GroupCallResultKind.NotFound);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockGroup(groupId, ct);
        var existing = await db.GroupCalls.FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (existing != null)
            return new(GroupCallResultKind.Conflict, new { message = "An active call already exists.", callId = existing.Id });

        var call = new GroupCall
        {
            ConversationId = groupId,
            CreatedByUserId = userId,
            LiveKitRoomName = $"group-{groupId:N}-{Guid.NewGuid():N}"
        };
        db.GroupCalls.Add(call);
        db.GroupCallParticipants.Add(new() { CallId = call.Id, UserId = userId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await Notify(groupId, "GroupCallStarted", new { call.Id, call.ConversationId, call.StartedAt });
        await Notify(groupId, "GroupCallIncoming", new { callId = call.Id, callerId = userId });
        var access = await WithToken(call, userId, deviceId!, ct);
        return access.Access is null
            ? new(GroupCallResultKind.Conflict, new { code = access.FailureCode ?? "VOICE_MICROPHONE_MUTE_UNVERIFIED" })
            : new(GroupCallResultKind.Ok, access.Access);
    }

    public async Task<GroupCallServiceResult> Active(Guid groupId, Guid userId, CancellationToken ct)
    {
        if (!await IsMember(groupId, userId, ct))
            return new(GroupCallResultKind.NotFound);

        var call = await db.GroupCalls.Include(x => x.Participants)
            .FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        return call == null
            ? new(GroupCallResultKind.NoContent)
            : new(GroupCallResultKind.Ok, ToDto(call));
    }

    public async Task<GroupCallServiceResult> Get(Guid groupId, Guid callId, Guid userId, CancellationToken ct)
    {
        if (!await IsMember(groupId, userId, ct))
            return new(GroupCallResultKind.NotFound);

        var call = await db.GroupCalls.Include(x => x.Participants)
            .FirstOrDefaultAsync(x => x.Id == callId && x.ConversationId == groupId, ct);
        return call == null
            ? new(GroupCallResultKind.NotFound)
            : new(GroupCallResultKind.Ok, ToDto(call));
    }

    public async Task<GroupCallServiceResult> Join(Guid groupId, Guid userId, string? deviceId, CancellationToken ct)
    {
        if (!ValidDeviceId(deviceId))
            return new(GroupCallResultKind.BadRequest, new { code = "VOICE_DEVICE_ID_REQUIRED" });

        if (!await IsMember(groupId, userId, ct))
            return new(GroupCallResultKind.NotFound);

        var call = await db.GroupCalls.Include(x => x.Participants)
            .FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (call == null)
            return new(GroupCallResultKind.NotFound, new { message = "No active call." });

        var participant = call.Participants.FirstOrDefault(x => x.UserId == userId);
        if (participant == null)
            call.Participants.Add(new() { CallId = call.Id, UserId = userId });
        else
            participant.LeftAt = null;
        await db.SaveChangesAsync(ct);

        await Notify(groupId, "GroupCallParticipantJoined", new { callId = call.Id, userId });
        await Notify(groupId, "GroupCallIncoming", new { callId = call.Id, callerId = call.CreatedByUserId });
        var access = await WithToken(call, userId, deviceId!, ct);
        return access.Access is null
            ? new(GroupCallResultKind.Conflict, new { code = access.FailureCode ?? "VOICE_MICROPHONE_MUTE_UNVERIFIED" })
            : new(GroupCallResultKind.Ok, access.Access);
    }

    public async Task<GroupCallServiceResult> Leave(Guid groupId, Guid userId, CancellationToken ct)
    {
        if (!await IsMember(groupId, userId, ct))
            return new(GroupCallResultKind.NotFound);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockGroup(groupId, ct);
        var call = await db.GroupCalls.Include(x => x.Participants)
            .FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (call == null)
            return new(GroupCallResultKind.NoContent);

        var participant = call.Participants.FirstOrDefault(x => x.UserId == userId && x.LeftAt == null);
        if (participant != null)
            participant.LeftAt = DateTime.UtcNow;
        if (!call.Participants.Any(x => x.LeftAt == null))
        {
            call.Status = "ENDED";
            call.EndedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await Notify(groupId, "GroupCallParticipantLeft", new { callId = call.Id, userId });
        if (call.Status == "ENDED")
            await Notify(groupId, "GroupCallEnded", new { callId = call.Id, call.EndedAt });
        return new(GroupCallResultKind.NoContent);
    }

    public async Task<GroupCallServiceResult> End(Guid groupId, Guid userId, CancellationToken ct)
    {
        if (!await IsMember(groupId, userId, ct))
            return new(GroupCallResultKind.NotFound);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockGroup(groupId, ct);
        var call = await db.GroupCalls.Include(x => x.Participants)
            .FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (call == null)
            return new(GroupCallResultKind.NoContent);

        var role = await db.ConversationMembers.Where(x => x.ConversationId == groupId && x.UserId == userId)
            .Select(x => x.Role).FirstAsync(ct);
        if (call.CreatedByUserId != userId && role != "OWNER" && role != "ADMIN")
            return new(GroupCallResultKind.Forbid);

        call.Status = "ENDED";
        call.EndedAt = DateTime.UtcNow;
        foreach (var participant in call.Participants.Where(x => x.LeftAt == null))
            participant.LeftAt = call.EndedAt;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await Notify(groupId, "GroupCallEnded", new { callId = call.Id, call.EndedAt });
        return new(GroupCallResultKind.NoContent);
    }

    private Task<bool> IsMember(Guid groupId, Guid userId, CancellationToken ct) =>
        db.Conversations.AnyAsync(c => c.Id == groupId && c.Type == "GROUP" && c.Members.Any(m => m.UserId == userId), ct);

    private Task LockGroup(Guid groupId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({groupId.ToString()}, 0))", ct);

    private Task Notify(Guid groupId, string eventName, object payload) =>
        hub.Clients.Group($"direct_conversation:{groupId:N}").SendAsync(eventName, payload);

    private static bool ValidDeviceId(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 100;

    private static object ToDto(GroupCall call) => new
    {
        call.Id,
        call.ConversationId,
        call.CreatedByUserId,
        call.StartedAt,
        call.EndedAt,
        call.Status,
        Participants = call.Participants.Where(participant => participant.LeftAt == null)
            .Select(participant => new { participant.UserId, participant.JoinedAt })
    };

    private Task<VoiceSessionTokenResult> WithToken(GroupCall call, Guid userId, string deviceId, CancellationToken ct) =>
        voiceSessions.RegisterAndIssueAsync(userId, deviceId, "GROUP", call.Id, call.LiveKitRoomName, call.Id, ct);
}
