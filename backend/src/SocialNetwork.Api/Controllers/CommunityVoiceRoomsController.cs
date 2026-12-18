using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Api.Services.Calls;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/communities/{communityId:guid}/rooms/{roomId:guid}/voice")]
public sealed class CommunityVoiceRoomsController(
    IRoomService rooms,
    ICurrentUser user,
    IVoiceSessionTokenService voiceSessions,
    ICommunityVoiceModerationService moderation) : ControllerBase
{
    [HttpPost("token")]
    public async Task<IActionResult> GetToken(Guid communityId, Guid roomId, CancellationToken ct)
    {
        // GetRoomAsync applies the existing community membership and room visibility rules,
        // returning 404 when the caller cannot view the room.
        var room = await rooms.GetRoomAsync(user.UserId, communityId, roomId, ct);
        if (room.Status != RoomStatus.Active) return NotFound();
        if (room.Type != RoomType.Voice) return BadRequest(new { message = "This room is not a voice room." });

        var deviceId = Request.Headers["X-Voice-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId) || deviceId.Length > 100) return BadRequest(new { code = "VOICE_DEVICE_ID_REQUIRED" });
        var roomName = $"community-{communityId:N}-voice-{roomId:N}";
        var access = await voiceSessions.RegisterAndIssueAsync(user.UserId, deviceId, "COMMUNITY", roomId, roomName, null, ct);
        if (access.Access is not null) return Ok(access.Access);
        if (access.FailureCode == "VOICE_SESSION_RESOURCE_UNAVAILABLE") return NotFound();
        return Conflict(new { code = access.FailureCode ?? "VOICE_MICROPHONE_MUTE_UNVERIFIED" });
    }

    [HttpPost("members/{targetUserId:guid}/mute")]
    public async Task<IActionResult> MuteMember(
        Guid communityId,
        Guid roomId,
        Guid targetUserId,
        CancellationToken ct)
    {
        await moderation.MuteMemberAsync(
            communityId,
            roomId,
            user.UserId,
            targetUserId,
            ct);
        return NoContent();
    }

    [HttpPost("members/{targetUserId:guid}/kick")]
    public async Task<IActionResult> KickMember(
        Guid communityId,
        Guid roomId,
        Guid targetUserId,
        CancellationToken ct)
    {
        await moderation.RemoveMemberAsync(
            communityId,
            roomId,
            user.UserId,
            targetUserId,
            ct);
        return NoContent();
    }
}
