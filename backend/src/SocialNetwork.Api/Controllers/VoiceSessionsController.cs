using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Services.Calls;
using SocialNetwork.Application.Common.Interfaces;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/voice-sessions")]
public sealed class VoiceSessionsController(IVoiceSessionService service, ICurrentUser user) : ControllerBase
{
    public sealed record RegisterRequest(string SessionType, Guid ResourceId, string DeviceInstanceId);
    public sealed record TransitionRequest(bool Enabled, long Version, bool PreserveDesired = false, bool ReserveOnly = false);
    public sealed record ReleaseRequest(long Version);

    [HttpPost]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct) =>
        ToActionResult(await service.Register(user.UserId,
            new VoiceSessionRegisterCommand(request.SessionType, request.ResourceId, request.DeviceInstanceId), ct));

    [HttpPost("{id:guid}/heartbeat")]
    public async Task<IActionResult> Heartbeat(Guid id, CancellationToken ct) =>
        ToActionResult(await service.Heartbeat(id, user.UserId, Request.Headers["X-Voice-Device-Id"].ToString(), ct));

    [HttpPost("{id:guid}/microphone")]
    public async Task<IActionResult> Microphone(Guid id, TransitionRequest request, CancellationToken ct) =>
        ToActionResult(await service.Microphone(id, user.UserId, Request.Headers["X-Voice-Device-Id"].ToString(),
            new VoiceSessionTransitionCommand(request.Enabled, request.Version, request.PreserveDesired, request.ReserveOnly), ct));

    [HttpPost("{id:guid}/release")]
    public async Task<IActionResult> Release(Guid id, ReleaseRequest request, CancellationToken ct) =>
        ToActionResult(await service.Release(id, user.UserId, Request.Headers["X-Voice-Device-Id"].ToString(),
            new VoiceSessionReleaseCommand(request.Version), ct));

    [HttpPost("{id:guid}/reconcile")]
    public async Task<IActionResult> Reconcile(Guid id, CancellationToken ct) =>
        ToActionResult(await service.Reconcile(id, user.UserId, Request.Headers["X-Voice-Device-Id"].ToString(), ct));

    private IActionResult ToActionResult(VoiceSessionServiceResult result) => result.Kind switch
    {
        VoiceSessionResultKind.Ok => Ok(result.Body),
        VoiceSessionResultKind.BadRequest => result.Body is null ? BadRequest() : BadRequest(result.Body),
        VoiceSessionResultKind.NotFound => NotFound(),
        VoiceSessionResultKind.Conflict => Conflict(result.Body),
        VoiceSessionResultKind.NoContent => NoContent(),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Kind, "Unknown voice session result.")
    };
}
