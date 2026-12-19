using Microsoft.AspNetCore.SignalR;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Application.Common.Realtime;

namespace SocialNetwork.Api.Realtime;

public sealed class SignalRRealtimeNotifier
    : IRealtimeNotifier
{
    private readonly IHubContext<RealtimeHub> _hubContext;
    private readonly IRealtimeConnectionRegistry _connections;
    private readonly ILogger<SignalRRealtimeNotifier> _logger;

    public SignalRRealtimeNotifier(
        IHubContext<RealtimeHub> hubContext,
        IRealtimeConnectionRegistry connections,
        ILogger<SignalRRealtimeNotifier> logger)
    {
        _hubContext = hubContext;
        _connections = connections;
        _logger = logger;
    }

    public Task<int> SendToUserAsync(
        Guid userId,
        string eventName,
        object data,
        CancellationToken cancellationToken = default,
        Guid? eventId = null)
    {
        return SendToConnectionsAsync(userId, eventName, data, cancellationToken, eventId);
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

    public async Task<int> SendToRoomAsync(
        Guid roomId,
        IEnumerable<Guid> recipientUserIds,
        string eventName,
        object data,
        CancellationToken cancellationToken = default,
        Guid? eventId = null)
    {
        var groupName = $"room:{roomId:N}";
        var roomConnections = (await _connections.GetConnectionsForGroupAsync(groupName, cancellationToken)).ToHashSet(StringComparer.Ordinal);
        if (roomConnections.Count == 0) return 0;

        var connectionIds = new List<string>();
        foreach (var recipientUserId in recipientUserIds.Distinct())
        {
            var recipientConnections = await _connections.GetConnectionsAsync(recipientUserId, cancellationToken);
            connectionIds.AddRange(recipientConnections.Where(roomConnections.Contains));
        }

        connectionIds = connectionIds.Distinct(StringComparer.Ordinal).ToList();
        if (connectionIds.Count == 0) return 0;

        await _hubContext.Clients.Clients(connectionIds).SendAsync(eventName, data, cancellationToken);
        return connectionIds.Count;
    }

    private async Task<int> SendToConnectionsAsync(
        Guid userId,
        string eventName,
        object data,
        CancellationToken cancellationToken,
        Guid? eventId = null)
    {
        var ids = await _connections.GetConnectionsAsync(userId, cancellationToken);
        var diagnosticEvent = eventId.HasValue && (eventName is "MessageCreated" or "ReactionUpdated");
        if (ids.Count == 0)
        {
            if (diagnosticEvent)
                _logger.LogWarning(
                    "SignalR delivery skipped: EventId {EventId}, EventName {EventName}, RecipientUserId {RecipientUserId}, ConnectionCount 0",
                    eventId, eventName, userId);
            return 0;
        }

        if (diagnosticEvent)
        {
            var loggedConnectionIds = ids
                .Select(id => id[..Math.Min(12, id.Length)])
                .ToArray();
            _logger.LogInformation(
                "SignalR send starting: EventId {EventId}, EventName {EventName}, RecipientUserId {RecipientUserId}, ConnectionCount {ConnectionCount}, ConnectionIds {ConnectionIds}",
                eventId, eventName, userId, ids.Count, loggedConnectionIds);
        }

        try
        {
            await _hubContext.Clients.Clients(ids).SendAsync(eventName, data, cancellationToken);
            if (diagnosticEvent)
                _logger.LogInformation(
                    "SignalR send completed: EventId {EventId}, EventName {EventName}, RecipientUserId {RecipientUserId}, ConnectionCount {ConnectionCount}",
                    eventId, eventName, userId, ids.Count);
            return ids.Count;
        }
        catch (Exception ex)
        {
            if (diagnosticEvent)
                _logger.LogError(
                    ex,
                    "SignalR send failed: EventId {EventId}, EventName {EventName}, RecipientUserId {RecipientUserId}, ConnectionCount {ConnectionCount}",
                    eventId, eventName, userId, ids.Count);
            throw;
        }
    }
}
