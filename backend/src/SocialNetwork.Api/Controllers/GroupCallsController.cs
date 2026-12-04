using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/groups/{groupId:guid}/calls")]
public sealed class GroupCallsController(AppDbContext db, ICurrentUser user, IVoiceSessionTokenService voiceSessions, IHubContext<RealtimeHub> hub) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start(Guid groupId, CancellationToken ct)
    {
        if (!ValidDeviceId()) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        var denied = await MembershipError(groupId, ct); if (denied != null) return denied;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({groupId.ToString()}, 0))", ct);
        var existing = await db.GroupCalls.FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (existing != null) return Conflict(new { message = "An active call already exists.", callId = existing.Id });
        var call = new GroupCall { ConversationId = groupId, CreatedByUserId = user.UserId, LiveKitRoomName = $"group-{groupId:N}-{Guid.NewGuid():N}" };
        db.GroupCalls.Add(call); db.GroupCallParticipants.Add(new() { CallId = call.Id, UserId = user.UserId });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        await Notify(groupId, "GroupCallStarted", new { call.Id, call.ConversationId, call.StartedAt });
        await Notify(groupId, "GroupCallIncoming", new { callId = call.Id, callerId = user.UserId });
        var access = await WithToken(call, ct);
        return access.Access is null ? Conflict(new { code = access.FailureCode ?? "VOICE_MICROPHONE_MUTE_UNVERIFIED" }) : Ok(access.Access);
    }

    [HttpGet("active")]
    public async Task<IActionResult> Active(Guid groupId, CancellationToken ct)
    {
        var denied = await MembershipError(groupId, ct); if (denied != null) return denied;
        var call = await db.GroupCalls.Include(x => x.Participants).FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        return call == null ? NoContent() : Ok(ToDto(call));
    }

    [HttpGet("{callId:guid}")]
    public async Task<IActionResult> Get(Guid groupId, Guid callId, CancellationToken ct)
    {
        var denied = await MembershipError(groupId, ct); if (denied != null) return denied;
        var call = await db.GroupCalls.Include(x => x.Participants).FirstOrDefaultAsync(x => x.Id == callId && x.ConversationId == groupId, ct);
        return call == null ? NotFound() : Ok(ToDto(call));
    }

    [HttpPost("join")]
    public async Task<IActionResult> Join(Guid groupId, CancellationToken ct)
    {
        if (!ValidDeviceId()) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        var denied = await MembershipError(groupId, ct); if (denied != null) return denied;
        var call = await db.GroupCalls.Include(x => x.Participants).FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (call == null) return NotFound(new { message = "No active call." });
        var p = call.Participants.FirstOrDefault(x => x.UserId == user.UserId);
        if (p == null) call.Participants.Add(new() { CallId = call.Id, UserId = user.UserId }); else p.LeftAt = null;
        await db.SaveChangesAsync(ct);
        await Notify(groupId, "GroupCallParticipantJoined", new { callId = call.Id, userId = user.UserId });
        await Notify(groupId, "GroupCallIncoming", new { callId = call.Id, callerId = call.CreatedByUserId });
        var access = await WithToken(call, ct);
        return access.Access is null ? Conflict(new { code = access.FailureCode ?? "VOICE_MICROPHONE_MUTE_UNVERIFIED" }) : Ok(access.Access);
    }

    [HttpPost("leave")]
    public async Task<IActionResult> Leave(Guid groupId, CancellationToken ct)
    {
        var denied = await MembershipError(groupId, ct); if (denied != null) return denied;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({groupId.ToString()}, 0))", ct);
        var call = await db.GroupCalls.Include(x => x.Participants).FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (call == null) return NoContent();
        var p = call.Participants.FirstOrDefault(x => x.UserId == user.UserId && x.LeftAt == null);
        if (p != null) p.LeftAt = DateTime.UtcNow;
        if (!call.Participants.Any(x => x.LeftAt == null)) { call.Status = "ENDED"; call.EndedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        await Notify(groupId, "GroupCallParticipantLeft", new { callId = call.Id, userId = user.UserId });
        if (call.Status == "ENDED") await Notify(groupId, "GroupCallEnded", new { callId = call.Id, call.EndedAt });
        return NoContent();
    }

    [HttpPost("end")]
    public async Task<IActionResult> End(Guid groupId, CancellationToken ct)
    {
        var denied = await MembershipError(groupId, ct); if (denied != null) return denied;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({groupId.ToString()}, 0))", ct);
        var call = await db.GroupCalls.Include(x => x.Participants).FirstOrDefaultAsync(x => x.ConversationId == groupId && x.Status == "ACTIVE", ct);
        if (call == null) return NoContent();
        var role = await db.ConversationMembers.Where(x => x.ConversationId == groupId && x.UserId == user.UserId).Select(x => x.Role).FirstAsync(ct);
        if (call.CreatedByUserId != user.UserId && role != "OWNER" && role != "ADMIN") return Forbid();
        call.Status = "ENDED"; call.EndedAt = DateTime.UtcNow;
        foreach (var p in call.Participants.Where(x => x.LeftAt == null)) p.LeftAt = call.EndedAt;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        await Notify(groupId, "GroupCallEnded", new { callId = call.Id, call.EndedAt });
        return NoContent();
    }

    private async Task<IActionResult?> MembershipError(Guid groupId, CancellationToken ct)
    {
        var isMember = await db.Conversations.AnyAsync(c => c.Id == groupId && c.Type == "GROUP" && c.Members.Any(m => m.UserId == user.UserId), ct);
        return isMember ? null : NotFound();
    }
    private Task Notify(Guid groupId, string evt, object payload) => hub.Clients.Group($"direct_conversation:{groupId:N}").SendAsync(evt, payload);
    private bool ValidDeviceId() { var id = Request.Headers["X-Voice-Device-Id"].ToString(); return !string.IsNullOrWhiteSpace(id) && id.Length <= 100; }
    private object ToDto(GroupCall c) => new { c.Id, c.ConversationId, c.CreatedByUserId, c.StartedAt, c.EndedAt, c.Status, Participants = c.Participants.Where(p => p.LeftAt == null).Select(p => new { p.UserId, p.JoinedAt }) };
    private async Task<VoiceSessionTokenResult> WithToken(GroupCall c, CancellationToken ct) => await voiceSessions.RegisterAndIssueAsync(user.UserId,
        Request.Headers["X-Voice-Device-Id"].ToString(), "GROUP", c.Id, c.LiveKitRoomName, c.Id, ct);
}
