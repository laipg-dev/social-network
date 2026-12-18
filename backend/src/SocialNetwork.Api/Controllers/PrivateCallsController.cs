using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Services.Calls;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/private-calls")]
public sealed class PrivateCallsController(IPrivateCallService service) : ControllerBase
{
    [HttpPost("conversations/{conversationId:guid}")]
    public Task<IActionResult> Start(Guid conversationId, CancellationToken ct) =>
        service.Start(conversationId, ct);

    [HttpGet("active")]
    public Task<IActionResult> Active(CancellationToken ct) =>
        service.Active(ct);

    [HttpGet("{callId:guid}")]
    public Task<IActionResult> Get(Guid callId, CancellationToken ct) =>
        service.Get(callId, ct);

    [HttpPost("{callId:guid}/accept")]
    public Task<IActionResult> Accept(Guid callId, CancellationToken ct) =>
        service.Accept(callId, Request.Headers["X-Voice-Device-Id"].ToString(), ct);

    [HttpPost("{callId:guid}/reject")]
    public Task<IActionResult> Reject(Guid callId, CancellationToken ct) =>
        service.Reject(callId, ct);

    [HttpPost("{callId:guid}/cancel")]
    public Task<IActionResult> Cancel(Guid callId, CancellationToken ct) =>
        service.Cancel(callId, ct);

    [HttpPost("{callId:guid}/end")]
    public Task<IActionResult> End(Guid callId, CancellationToken ct) =>
        service.End(callId, ct);

    [HttpPost("{callId:guid}/connected")]
    public Task<IActionResult> Connected(Guid callId, CancellationToken ct) =>
        service.Connected(callId, ct);

    [HttpPost("{callId:guid}/token")]
    public Task<IActionResult> Token(Guid callId, CancellationToken ct) =>
        service.Token(callId, Request.Headers["X-Voice-Device-Id"].ToString(), ct);
}
