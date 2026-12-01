using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Common.Realtime;

namespace SocialNetwork.Api.Controllers;

[ApiController]
[Route("api/realtime")]
public sealed class RealtimeConnectionsController(ICurrentUser currentUser, IRealtimeConnectionRegistry registry, IPresenceService presence, Microsoft.AspNetCore.SignalR.IHubContext<SocialNetwork.Api.Hubs.RealtimeHub> hub) : ControllerBase
{
    [HttpDelete("connections")]
    public async Task<IActionResult> RevokeConnections(CancellationToken cancellationToken)
    {
        var ids = await presence.RevokeConnectionsAsync(currentUser.UserId, cancellationToken);
        foreach (var id in ids)
        {
            var groups = await registry.RemoveSubscriptionsAsync(id, cancellationToken);
            foreach (var group in groups) await hub.Groups.RemoveFromGroupAsync(id, group, cancellationToken);
            await hub.Clients.Client(id).SendAsync("AuthenticationRevoked", cancellationToken: cancellationToken);
        }
        return NoContent();
    }
}
