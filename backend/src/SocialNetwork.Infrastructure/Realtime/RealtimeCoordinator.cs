using SocialNetwork.Application.Common.Realtime;

namespace SocialNetwork.Infrastructure.Realtime;

public sealed class RealtimeCoordinator(IRealtimeNotifier notifier, IRealtimeSubscriptionAuthorization authorization) : IRealtimeCoordinator
{
    public async Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(
        RealtimeDelivery delivery,
        CancellationToken cancellationToken = default)
    {
        var scopeType = delivery.Event.ScopeType.Trim().ToUpperInvariant();
        IReadOnlyCollection<Guid> authorized;
        if (scopeType == "USER" && Guid.TryParse(delivery.Event.ScopeId, out var targetUser))
            authorized = [targetUser];
        else
            authorized = await authorization.ResolveRecipientsAsync(scopeType, Guid.TryParse(delivery.Event.ScopeId, out var resourceId) ? resourceId : Guid.Empty, cancellationToken);
        var requested = (delivery.RecipientUserIds.Count == 0 ? authorized : authorized.Intersect(delivery.RecipientUserIds)).Distinct().ToArray();
        var body = new { delivery.Event, eventId = delivery.Event.EventId };
        var connectionCount = 0;
        if (scopeType == "ROOM" && Guid.TryParse(delivery.Event.ScopeId, out var roomId))
        {
            connectionCount = await notifier.SendToRoomAsync(
                roomId, requested, delivery.Event.EventType, body, cancellationToken, delivery.Event.EventId);
            return (requested.Length, connectionCount);
        }
        foreach (var userId in requested)
            connectionCount += await notifier.SendToUserAsync(
                userId, delivery.Event.EventType, body, cancellationToken, delivery.Event.EventId);
        return (requested.Length, connectionCount);
    }
}
