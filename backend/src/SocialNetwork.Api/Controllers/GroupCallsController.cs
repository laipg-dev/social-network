using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Services.Calls;
using SocialNetwork.Application.Common.Interfaces;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/groups/{groupId:guid}/calls")]
public sealed class GroupCallsController(IGroupCallService service, ICurrentUser user) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start(Guid groupId, CancellationToken ct) =>
        ToActionResult(await service.Start(groupId, user.UserId, Request.Headers["X-Voice-Device-Id"].ToString(), ct));

    [HttpGet("active")]
    public async Task<IActionResult> Active(Guid groupId, CancellationToken ct) =>
        ToActionResult(await service.Active(groupId, user.UserId, ct));

    [HttpGet("{callId:guid}")]
    public async Task<IActionResult> Get(Guid groupId, Guid callId, CancellationToken ct) =>
        ToActionResult(await service.Get(groupId, callId, user.UserId, ct));

    [HttpPost("join")]
    public async Task<IActionResult> Join(Guid groupId, CancellationToken ct) =>
        ToActionResult(await service.Join(groupId, user.UserId, Request.Headers["X-Voice-Device-Id"].ToString(), ct));

    [HttpPost("leave")]
    public async Task<IActionResult> Leave(Guid groupId, CancellationToken ct) =>
        ToActionResult(await service.Leave(groupId, user.UserId, ct));

    [HttpPost("end")]
    public async Task<IActionResult> End(Guid groupId, CancellationToken ct) =>
        ToActionResult(await service.End(groupId, user.UserId, ct));

    private IActionResult ToActionResult(GroupCallServiceResult result) => result.Kind switch
    {
        GroupCallResultKind.Ok => Ok(result.Body),
        GroupCallResultKind.NoContent => NoContent(),
        GroupCallResultKind.BadRequest => BadRequest(result.Body),
        GroupCallResultKind.NotFound => result.Body is null ? NotFound() : NotFound(result.Body),
        GroupCallResultKind.Conflict => Conflict(result.Body),
        GroupCallResultKind.Forbid => Forbid(),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Kind, "Unknown group call result.")
    };
}
