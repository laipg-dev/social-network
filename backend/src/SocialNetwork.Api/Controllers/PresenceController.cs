using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Common.Realtime;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/presence")]
public sealed class PresenceController(IPresenceService presence, ICurrentUser currentUser) : ControllerBase
{
    public sealed record BatchPresenceRequest(IReadOnlyList<Guid> UserIds);

    [HttpGet("{userId:guid}")]
    public async Task<IActionResult> Get(Guid userId, CancellationToken ct)
    {
        var rows = await presence.GetAuthorizedAsync(currentUser.UserId, [userId], ct);
        return rows.Count == 0 ? NotFound() : Ok(rows[0]);
    }

    [HttpPost("batch")]
    public async Task<IActionResult> Batch(BatchPresenceRequest request, CancellationToken ct)
    {
        if (request.UserIds is null || request.UserIds.Count > 100 || request.UserIds.Any(x => x == Guid.Empty))
            return BadRequest(new { message = "UserIds must contain at most 100 valid IDs." });
        return Ok(await presence.GetAuthorizedAsync(currentUser.UserId, request.UserIds, ct));
    }

    [HttpGet("friends")]
    public async Task<IActionResult> Friends(CancellationToken ct) => Ok(await presence.GetFriendsAsync(currentUser.UserId, ct));

    [HttpGet("conversations/{conversationId:guid}")]
    public async Task<IActionResult> Conversation(Guid conversationId, CancellationToken ct)
    {
        try { return Ok(await presence.GetConversationAsync(currentUser.UserId, conversationId, ct)); }
        catch (KeyNotFoundException) { return NotFound(); }
    }
}
