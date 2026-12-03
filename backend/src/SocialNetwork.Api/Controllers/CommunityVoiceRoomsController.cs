using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/communities/{communityId:guid}/rooms/{roomId:guid}/voice")]
public sealed class CommunityVoiceRoomsController(
    IRoomService rooms,
    ICurrentUser user,
    ILiveKitProvider liveKit) : ControllerBase
{
    [HttpPost("token")]
    public async Task<IActionResult> GetToken(Guid communityId, Guid roomId, CancellationToken ct)
    {
        // GetRoomAsync applies the existing community membership and room visibility rules,
        // returning 404 when the caller cannot view the room.
        var room = await rooms.GetRoomAsync(user.UserId, communityId, roomId, ct);
        if (room.Status != RoomStatus.Active) return NotFound();
        if (room.Type != RoomType.Voice) return BadRequest(new { message = "This room is not a voice room." });

        var identity = $"community-{communityId:N}-voice-{roomId:N}";
        return Ok(await liveKit.CreateOrGetParticipantAccessAsync(identity, user.UserId, ct));
    }
}
