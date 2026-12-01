namespace SocialNetwork.Application.Common.Realtime;

public interface IRealtimeConnectionRegistry
{
    Task<bool> ConnectedAsync(Guid userId, string connectionId, DateTime expiresAtUtc, CancellationToken cancellationToken = default);
    Task<bool> DisconnectedAsync(Guid userId, string connectionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<string>> GetConnectionsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<string>> RevokeUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<(Guid UserId, string ConnectionId)>> GetExpiredAsync(DateTime nowUtc, CancellationToken cancellationToken = default);
    Task AddSubscriptionAsync(string connectionId, string groupName, CancellationToken cancellationToken = default);
    Task RemoveSubscriptionAsync(string connectionId, string groupName, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<string>> RemoveSubscriptionsAsync(string connectionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<string>> GetConnectionsForGroupAsync(string groupName, CancellationToken cancellationToken = default);
    Task<bool> IsConnectionRevokedAsync(string connectionId, CancellationToken cancellationToken = default);
    Task<DateTime?> GetLastSeenAsync(Guid userId, CancellationToken cancellationToken = default);
}
