using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Services.Calls;

public sealed class PrivateCallService(
    AppDbContext db, ICurrentUser user, ILiveKitProvider liveKit, IVoiceSessionTokenService voiceSessions,
    IRealtimeNotifier notifier, IHubContext<RealtimeHub> hub, ILogger<PrivateCallService> logger) : IPrivateCallService
{
    private static readonly string[] ActiveStates = ["RINGING", "CONNECTING", "CONNECTED"];
    private static readonly TimeSpan RingTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan StaleCallTimeout = TimeSpan.FromSeconds(75);

    public async Task<IActionResult> Start(Guid conversationId, CancellationToken ct)
    {
        var participants = await db.ConversationMembers.AsNoTracking()
            .Where(x => x.ConversationId == conversationId)
            .Select(x => x.UserId).ToArrayAsync(ct);
        if (participants.Length != 2 || !participants.Contains(user.UserId)) return NotFound();
        var otherId = participants.Single(x => x != user.UserId);
        if (otherId == user.UserId) return BadRequest(new { message = "You cannot call yourself." });

        PrivateCall call;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await LockUsers(user.UserId, otherId, ct);
            var conversationValid = await db.Conversations.AnyAsync(x => x.Id == conversationId && x.Type == "DIRECT", ct);
            if (!conversationValid) return NotFound();
            var usable = await db.Users.Where(x => (x.Id == user.UserId || x.Id == otherId) && x.IsActive && (x.SuspendedUntil == null || x.SuspendedUntil <= DateTime.UtcNow)).CountAsync(ct);
            if (usable != 2) return Conflict(new { message = "A participant is unavailable." });
            if (await db.UserBlocks.AnyAsync(x => (x.BlockerId == user.UserId && x.BlockedId == otherId) || (x.BlockerId == otherId && x.BlockedId == user.UserId), ct)) return Forbid();

            var busy = await db.PrivateCalls.AnyAsync(x => ActiveStates.Contains(x.Status) && (x.CallerId == user.UserId || x.CalleeId == user.UserId || x.CallerId == otherId || x.CalleeId == otherId), ct);
            if (busy) return Conflict(new { message = "A participant is already in a call." });
            call = new PrivateCall { ConversationId = conversationId, CallerId = user.UserId, CalleeId = otherId,
                CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.Add(RingTimeout) };
            call.LiveKitRoomName = $"private-{call.Id:N}";
            db.PrivateCalls.Add(call);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        await NotifyUsers(call, "PrivateCallIncoming", ct);
        return Ok(await ToDto(call, ct));
    }

    public async Task<IActionResult> Active(CancellationToken ct)
    {
        var call = await db.PrivateCalls.AsNoTracking().Where(x => ActiveStates.Contains(x.Status) && (x.CallerId == user.UserId || x.CalleeId == user.UserId))
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        if (call is null) return NoContent();
        if (call.Status == "RINGING" && call.ExpiresAt <= DateTime.UtcNow)
        {
            var status = await ChangeStatus(call.Id, "MISSED", ["RINGING"], ct);
            if (status == "MISSED")
            {
                call.Status = status;
                await CloseRoomBestEffort(call.LiveKitRoomName, ct);
                await Publish(call, "PrivateCallMissed", ct);
            }
            return NoContent();
        }
        if (call.Status is "CONNECTING" or "CONNECTED")
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await LockUsers(call.CallerId, call.CalleeId, ct);
            var current = await db.PrivateCalls.AsNoTracking().FirstOrDefaultAsync(x => x.Id == call.Id, ct);
            if (current is null || !ActiveStates.Contains(current.Status)) { await tx.RollbackAsync(ct); return NoContent(); }
            var now = DateTime.UtcNow;
            if (current.Status is "CONNECTING" or "CONNECTED" && current.LastActivityAt < now - StaleCallTimeout)
            {
                var expired = await db.PrivateCalls.FirstAsync(x => x.Id == call.Id, ct);
                expired.Status = "ENDED"; expired.EndedAt = now;
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
                await CloseRoomBestEffort(expired.LiveKitRoomName, ct);
                await Publish(expired, "PrivateCallEnded", ct);
                return NoContent();
            }
            await db.PrivateCalls.Where(x => x.Id == current.Id && ActiveStates.Contains(x.Status))
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LastActivityAt, now), ct);
            await tx.CommitAsync(ct);
            call = current;
            call.LastActivityAt = now;
        }
        return Ok(await ToDto(call, ct));
    }

    public async Task<IActionResult> Get(Guid callId, CancellationToken ct)
    {
        var call = await FindForUser(callId, ct);
        if (call is null) return NotFound();
        if (call.Status == "RINGING" && call.ExpiresAt <= DateTime.UtcNow)
        {
            var status = await ChangeStatus(call.Id, "MISSED", ["RINGING"], ct);
            if (status == "MISSED")
            {
                call.Status = status;
                await CloseRoomBestEffort(call.LiveKitRoomName, ct);
                await Publish(call, "PrivateCallMissed", ct);
            }
        }
        return Ok(await ToDto(call, ct));
    }

    public async Task<IActionResult> Accept(Guid callId, string? deviceId, CancellationToken ct)
    {
        if (!ValidDeviceId(deviceId)) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        var call = await FindForUser(callId, ct);
        if (call is null) return NotFound();
        if (call.CalleeId != user.UserId) return Forbid();
        var status = await ChangeStatus(call.Id, "CONNECTING", ["RINGING"], ct, accept: true);
        if (status == "MISSED") { await CloseRoomBestEffort(call.LiveKitRoomName, ct); await Publish(call, "PrivateCallMissed", ct); return Conflict(new { message = "The call has expired." }); }
        if (status == "FAILED") { await CloseRoomBestEffort(call.LiveKitRoomName, ct); await Publish(call, "PrivateCallFailed", ct); return Conflict(new { message = "A participant is no longer available for calls." }); }
        if (status != "CONNECTING") return Conflict(new { message = "The call is no longer ringing." });
        await Publish(call, "PrivateCallConnecting", ct);
        try
        {
            var access = await voiceSessions.RegisterAndIssueAsync(user.UserId, deviceId!,
                "PRIVATE", call.Id, call.LiveKitRoomName, call.Id, ct);
            if (access.Access is null)
            {
                await TransitionFailure(call, ct);
                return Conflict(new { code = access.FailureCode ?? "VOICE_MICROPHONE_MUTE_UNVERIFIED", message = "Voice session ownership or microphone safety could not be verified." });
            }
            if (!await IsJoinable(call.Id, ct)) { await CloseRoomBestEffort(call.LiveKitRoomName, ct); return Conflict(new { message = "The call has ended." }); }
            return Ok(access.Access);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Private call {CallId} failed while accepting or issuing media access.", call.Id);
            await TransitionFailure(call, ct);
            return StatusCode(503, new { message = "Call media service is unavailable." });
        }
    }

    public Task<IActionResult> Reject(Guid callId, CancellationToken ct) => FinishRinging(callId, "REJECTED", "PrivateCallRejected", false, ct);

    public Task<IActionResult> Cancel(Guid callId, CancellationToken ct) => FinishRinging(callId, "CANCELLED", "PrivateCallCancelled", true, ct);

    public Task<IActionResult> End(Guid callId, CancellationToken ct) => FinishRinging(callId, "ENDED", "PrivateCallEnded", false, ct, allowConnected: true);

    public async Task<IActionResult> Connected(Guid callId, CancellationToken ct)
    {
        var call = await FindForUser(callId, ct);
        if (call is null) return NotFound();
        var status = await ChangeStatus(callId, "CONNECTED", ["CONNECTING", "CONNECTED"], ct, setConnected: true);
        if (status != "CONNECTED") return Conflict(new { message = "The call is no longer connecting." });
        await Publish(call, "PrivateCallConnected", ct);
        return Ok(await ToDto(call, ct));
    }

    public async Task<IActionResult> Token(Guid callId, string? deviceId, CancellationToken ct)
    {
        if (!ValidDeviceId(deviceId)) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        var call = await FindForUser(callId, ct);
        if (call is null) return NotFound();
        if (call.Status is not ("CONNECTING" or "CONNECTED")) return Conflict(new { message = "The call has not been accepted or has ended." });
        VoiceSessionTokenResult access;
        try
        {
            access = await voiceSessions.RegisterAndIssueAsync(user.UserId, deviceId!,
                "PRIVATE", call.Id, call.LiveKitRoomName, call.Id, ct);
            if (access.Access is null) return Conflict(new { code = access.FailureCode ?? "VOICE_MICROPHONE_MUTE_UNVERIFIED", message = "Voice session ownership or microphone safety could not be verified." });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Private call {CallId} media access verification failed.", call.Id);
            return StatusCode(503, new { code = "VOICE_MEDIA_VERIFICATION_UNAVAILABLE", message = "Microphone safety could not be verified. The call cannot connect yet." });
        }
        if (!await IsJoinable(call.Id, ct)) { await CloseRoomBestEffort(call.LiveKitRoomName, ct); return Conflict(new { message = "The call has ended." }); }
        return Ok(access.Access);
    }

    private async Task<IActionResult> FinishRinging(Guid id, string target, string eventName, bool callerOnly, CancellationToken ct, bool allowConnected = false)
    {
        var call = await FindForUser(id, ct);
        if (call is null) return NotFound();
        if (callerOnly ? call.CallerId != user.UserId : call.CallerId != user.UserId && call.CalleeId != user.UserId) return Forbid();
        if (target == "REJECTED" && call.CalleeId != user.UserId) return Forbid();
        if (call.Status == target) return NoContent();
        var from = allowConnected ? new[] { "CONNECTING", "CONNECTED" } : new[] { "RINGING" };
        var status = await ChangeStatus(id, target, from, ct);
        if (status != target) return Conflict(new { message = "The call state has already changed." });
        await CloseRoomBestEffort(call.LiveKitRoomName, ct);
        await Publish(call, eventName, ct);
        return NoContent();
    }

    private async Task<string?> ChangeStatus(Guid id, string target, string[] from, CancellationToken ct, bool accept = false, bool setConnected = false)
    {
        var call = await FindForUser(id, ct);
        if (call is null) return null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockUsers(call.CallerId, call.CalleeId, ct);
        call = await db.PrivateCalls.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (call is null || !from.Contains(call.Status)) return call?.Status;
        if (accept && call.ExpiresAt <= DateTime.UtcNow) { call.Status = "MISSED"; call.EndedAt = DateTime.UtcNow; }
        else if (accept)
        {
            var ids = new[] { call.CallerId, call.CalleeId };
            var usable = await db.Users.Where(x => ids.Contains(x.Id) && x.IsActive && (x.SuspendedUntil == null || x.SuspendedUntil <= DateTime.UtcNow)).CountAsync(ct);
            var permitted = usable == 2
                && !await db.UserBlocks.AnyAsync(x => (x.BlockerId == call.CallerId && x.BlockedId == call.CalleeId) || (x.BlockerId == call.CalleeId && x.BlockedId == call.CallerId), ct)
                && await db.Conversations.AnyAsync(x => x.Id == call.ConversationId && x.Type == "DIRECT" && x.Members.Count(m => ids.Contains(m.UserId)) == 2, ct);
            call.Status = permitted ? target : "FAILED";
            call.LastActivityAt = DateTime.UtcNow;
            if (permitted) call.AcceptedAt = DateTime.UtcNow; else call.EndedAt = DateTime.UtcNow;
        }
        else { call.Status = target; call.LastActivityAt = DateTime.UtcNow; if (setConnected) call.ConnectedAt ??= DateTime.UtcNow; if (target is "REJECTED" or "CANCELLED" or "ENDED") call.EndedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return call.Status;
    }

    private async Task TransitionFailure(PrivateCall call, CancellationToken ct)
    {
        await ChangeStatus(call.Id, "FAILED", ActiveStates, ct);
        await CloseRoomBestEffort(call.LiveKitRoomName, ct);
        await Publish(call, "PrivateCallFailed", ct);
    }

    private async Task CloseRoomBestEffort(string roomName, CancellationToken ct)
    {
        try { await liveKit.ClosePrivateCallRoomAsync(roomName, ct); }
        catch (Exception exception) { logger.LogWarning(exception, "LiveKit room cleanup failed for private call room {RoomName}.", roomName); }
    }

    private Task LockUsers(Guid a, Guid b, CancellationToken ct)
    {
        var ids = new[] { a, b }.Distinct().Order().ToArray();
        return LockNext(0);
        async Task LockNext(int index)
        {
            if (index >= ids.Length) return;
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({ids[index].ToString("N")}, 0))", ct);
            await LockNext(index + 1);
        }
    }

    private Task<PrivateCall?> FindForUser(Guid id, CancellationToken ct) => db.PrivateCalls.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.CallerId == user.UserId || x.CalleeId == user.UserId), ct);

    private Task<bool> IsJoinable(Guid id, CancellationToken ct) => db.PrivateCalls.AsNoTracking()
        .AnyAsync(x => x.Id == id && (x.Status == "CONNECTING" || x.Status == "CONNECTED"), ct);
    private static bool ValidDeviceId(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 100;

    private async Task<object> ToDto(PrivateCall c, CancellationToken ct)
    {
        var otherId = c.CallerId == user.UserId ? c.CalleeId : c.CallerId;
        var other = await db.Users.Where(x => x.Id == otherId).Select(x => new { x.Id, x.Username, displayName = x.Profile!.DisplayName, avatarUrl = x.Profile!.AvatarUrl }).SingleAsync(ct);
        return new { callId = c.Id, c.ConversationId, c.CallerId, c.CalleeId, c.Status, c.CreatedAt, c.ExpiresAt, c.AcceptedAt, c.ConnectedAt, c.EndedAt, otherUser = other };
    }

    private async Task NotifyUsers(PrivateCall call, string eventName, CancellationToken ct)
    {
        await notifier.SendToUserAsync(call.CalleeId, eventName, await ToDtoFor(call, call.CalleeId, ct), ct);
        await notifier.SendToUserAsync(call.CallerId, "PrivateCallStateChanged", await ToDtoFor(call, call.CallerId, ct), ct);
    }
    private async Task Publish(PrivateCall call, string eventName, CancellationToken ct)
    {
        var current = await db.PrivateCalls.AsNoTracking().FirstOrDefaultAsync(x => x.Id == call.Id, ct) ?? call;
        await notifier.SendToUsersAsync([current.CallerId, current.CalleeId], eventName, new { callId = current.Id, current.ConversationId, current.CallerId, current.CalleeId, current.Status, current.ExpiresAt, current.ConnectedAt, current.EndedAt }, ct);
        await hub.Clients.Group($"direct_conversation:{current.ConversationId:N}").SendAsync(eventName, new { callId = current.Id, current.Status }, ct);
    }
    private async Task<object> ToDtoFor(PrivateCall c, Guid recipientId, CancellationToken ct)
    {
        var otherId = recipientId == c.CallerId ? c.CalleeId : c.CallerId;
        var other = await db.Users.Where(x => x.Id == otherId).Select(x => new { x.Id, x.Username, displayName = x.Profile!.DisplayName, avatarUrl = x.Profile!.AvatarUrl }).SingleAsync(ct);
        return new { callId = c.Id, c.ConversationId, c.CallerId, c.CalleeId, c.Status, c.CreatedAt, c.ExpiresAt, otherUser = other };
    }

    private static IActionResult NotFound() => new NotFoundResult();
    private static IActionResult BadRequest(object value) => new BadRequestObjectResult(value);
    private static IActionResult Conflict(object value) => new ConflictObjectResult(value);
    private static IActionResult Forbid() => new ForbidResult();
    private static IActionResult NoContent() => new NoContentResult();
    private static IActionResult Ok(object? value) => new OkObjectResult(value);
    private static IActionResult StatusCode(int statusCode, object value) => new ObjectResult(value) { StatusCode = statusCode };
}



