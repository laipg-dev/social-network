using Microsoft.AspNetCore.Mvc;

namespace SocialNetwork.Api.Services.Calls;

public interface IPrivateCallService
{
    Task<IActionResult> Start(Guid conversationId, CancellationToken ct);
    Task<IActionResult> Active(CancellationToken ct);
    Task<IActionResult> Get(Guid callId, CancellationToken ct);
    Task<IActionResult> Accept(Guid callId, string? deviceId, CancellationToken ct);
    Task<IActionResult> Reject(Guid callId, CancellationToken ct);
    Task<IActionResult> Cancel(Guid callId, CancellationToken ct);
    Task<IActionResult> End(Guid callId, CancellationToken ct);
    Task<IActionResult> Connected(Guid callId, CancellationToken ct);
    Task<IActionResult> Token(Guid callId, string? deviceId, CancellationToken ct);
}
