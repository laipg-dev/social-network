using Microsoft.AspNetCore.SignalR;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Application.Common.Realtime;

namespace SocialNetwork.Api.Realtime;

public sealed class SignalRRealtimeNotifier
    : IRealtimeNotifier
{
    private readonly IHubContext<RealtimeHub> _hubContext;
    private readonly IRealtimeConnectionRegistry _connections;

    public SignalRRealtimeNotifier(
        IHubContext<RealtimeHub> hubContext,
        IRealtimeConnectionRegistry connections)
    {
        _hubContext = hubContext;
        _connections = connections;
    }

    public Task SendToUserAsync(
        Guid userId,
        string eventName,
        object data,
        CancellationToken cancellationToken = default)
    {
        return SendToConnectionsAsync(userId, eventName, data, cancellationToken);
    }

    public Task SendToUsersAsync(
        IEnumerable<Guid> userIds,
        string eventName,
        object data,
        CancellationToken cancellationToken = default)
    {
        return Task.WhenAll(userIds.Distinct().Select(id => SendToConnectionsAsync(id, eventName, data, cancellationToken)));
    }

    public Task SendToGroupAsync(
        string groupName,
        string eventName,
        object data,
        CancellationToken cancellationToken = default)
    {
        return _hubContext.Clients
            .Group(groupName)
            .SendAsync(
                eventName,
                data,
                cancellationToken);
    }

    private async Task SendToConnectionsAsync(Guid userId, string eventName, object data, CancellationToken cancellationToken)
    {
        var ids = await _connections.GetConnectionsAsync(userId, cancellationToken);
        if (ids.Count == 0) return;
        await _hubContext.Clients.Clients(ids).SendAsync(eventName, data, cancellationToken);
    }
}
