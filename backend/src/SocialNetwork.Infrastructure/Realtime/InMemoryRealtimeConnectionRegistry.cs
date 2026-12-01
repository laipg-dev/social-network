using System.Collections.Concurrent;
using SocialNetwork.Application.Common.Realtime;

namespace SocialNetwork.Infrastructure.Realtime;

// Process-local by design. Multi-instance subscription revocation requires a distributed
// IRealtimeConnectionRegistry implementation or a distributed revocation publisher/backplane.
public sealed class InMemoryRealtimeConnectionRegistry : IRealtimeConnectionRegistry
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, DateTime>> _connections = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _subscriptions = new();
    private readonly ConcurrentDictionary<string, byte> _revoked = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _lastSeen = new();
    private readonly object _connectionGate = new();

    public Task<bool> ConnectedAsync(Guid userId, string connectionId, DateTime expiresAtUtc, CancellationToken cancellationToken = default)
    {
        lock (_connectionGate)
        {
            var entries = _connections.GetOrAdd(userId, _ => new());
            var wasOffline = !entries.Any(x => x.Value > DateTime.UtcNow);
            entries.AddOrUpdate(connectionId, expiresAtUtc, (_, _) => expiresAtUtc);
            _lastSeen.TryRemove(userId, out _);
            _revoked.TryRemove(connectionId, out _);
            return Task.FromResult(wasOffline);
        }
    }

    public Task<bool> DisconnectedAsync(Guid userId, string connectionId, CancellationToken cancellationToken = default)
    {
        lock (_connectionGate)
        {
            var becameOffline = false;
            if (_connections.TryGetValue(userId, out var entries))
            {
                var removed = entries.TryRemove(connectionId, out _);
                if (removed && !entries.Any(x => x.Value > DateTime.UtcNow))
                {
                    _connections.TryRemove(new KeyValuePair<Guid, ConcurrentDictionary<string, DateTime>>(userId, entries));
                    _lastSeen[userId] = DateTime.UtcNow;
                    becameOffline = true;
                }
            }
            _revoked.TryRemove(connectionId, out _);
            _subscriptions.TryRemove(connectionId, out _);
            return Task.FromResult(becameOffline);
        }
    }

    public Task<IReadOnlyCollection<string>> GetConnectionsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<string>>(_connections.TryGetValue(userId, out var entries) ? entries.Where(x => x.Value > DateTime.UtcNow).Select(x => x.Key).ToArray() : Array.Empty<string>());

    public Task<IReadOnlyCollection<string>> RevokeUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        lock (_connectionGate)
        {
            if (!_connections.TryRemove(userId, out var entries)) return Task.FromResult<IReadOnlyCollection<string>>(Array.Empty<string>());
            var ids = entries.Keys.ToArray();
            foreach (var id in ids) _revoked.TryAdd(id, 0);
            if (ids.Length > 0) _lastSeen[userId] = DateTime.UtcNow;
            return Task.FromResult<IReadOnlyCollection<string>>(ids);
        }
    }

    public Task<IReadOnlyCollection<(Guid UserId, string ConnectionId)>> GetExpiredAsync(DateTime nowUtc, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<(Guid UserId, string ConnectionId)>>(_connections.SelectMany(user => user.Value.Where(x => x.Value <= nowUtc).Select(x => (user.Key, x.Key))).ToArray());

    public Task AddSubscriptionAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
    {
        _subscriptions.GetOrAdd(connectionId, _ => new()).TryAdd(groupName, 0);
        return Task.CompletedTask;
    }

    public Task RemoveSubscriptionAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
    {
        if (_subscriptions.TryGetValue(connectionId, out var groups))
        {
            groups.TryRemove(groupName, out _);
            if (groups.IsEmpty) _subscriptions.TryRemove(new KeyValuePair<string, ConcurrentDictionary<string, byte>>(connectionId, groups));
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyCollection<string>> RemoveSubscriptionsAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        if (!_subscriptions.TryRemove(connectionId, out var groups)) return Task.FromResult<IReadOnlyCollection<string>>(Array.Empty<string>());
        return Task.FromResult<IReadOnlyCollection<string>>(groups.Keys.ToArray());
    }

    public Task<IReadOnlyCollection<string>> GetConnectionsForGroupAsync(string groupName, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<string>>(_subscriptions.Where(x => x.Value.ContainsKey(groupName)).Select(x => x.Key).ToArray());

    public Task<bool> IsConnectionRevokedAsync(string connectionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_revoked.ContainsKey(connectionId));

    public Task<DateTime?> GetLastSeenAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_lastSeen.TryGetValue(userId, out var value) ? (DateTime?)value : null);
}
