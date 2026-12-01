using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Realtime;

public sealed class SignalRRealtimeAccessRevoker(IRealtimeConnectionRegistry registry, IHubContext<RealtimeHub> hub, AppDbContext db) : IRealtimeAccessRevoker
{
    public async Task RevokeResourceAsync(string resourceType, Guid resourceId, CancellationToken cancellationToken = default)
    {
        var group = $"{resourceType.Trim().ToLowerInvariant()}:{resourceId:N}";
        var groups = new HashSet<string>(StringComparer.Ordinal) { group };
        if (resourceType.Equals("COMMUNITY", StringComparison.OrdinalIgnoreCase))
        {
            var roomIds = await db.Rooms.AsNoTracking().Where(x => x.CommunityId == resourceId).Select(x => x.Id).ToArrayAsync(cancellationToken);
            foreach (var roomId in roomIds) groups.Add($"room:{roomId:N}");
        }
        var connections = new HashSet<string>(StringComparer.Ordinal);
        foreach (var subscribedGroup in groups)
            connections.UnionWith(await registry.GetConnectionsForGroupAsync(subscribedGroup, cancellationToken));
        foreach (var connection in connections)
        {
            foreach (var subscribedGroup in groups)
            {
                await hub.Groups.RemoveFromGroupAsync(connection, subscribedGroup, cancellationToken);
                await registry.RemoveSubscriptionAsync(connection, subscribedGroup, cancellationToken);
            }
        }
    }

    public async Task RevokeUserResourceAsync(Guid userId, string resourceType, Guid resourceId, CancellationToken cancellationToken = default)
    {
        var group = $"{resourceType.Trim().ToLowerInvariant()}:{resourceId:N}";
        var connections = await registry.GetConnectionsAsync(userId, cancellationToken);
        var groups = new HashSet<string>(StringComparer.Ordinal) { group };
        if (resourceType.Equals("COMMUNITY", StringComparison.OrdinalIgnoreCase))
        {
            var roomIds = await db.Rooms.AsNoTracking().Where(x => x.CommunityId == resourceId).Select(x => x.Id).ToArrayAsync(cancellationToken);
            foreach (var roomId in roomIds) groups.Add($"room:{roomId:N}");
        }
        foreach (var connection in connections)
        {
            foreach (var subscribedGroup in groups)
            {
                await hub.Groups.RemoveFromGroupAsync(connection, subscribedGroup, cancellationToken);
                await registry.RemoveSubscriptionAsync(connection, subscribedGroup, cancellationToken);
            }
        }
    }

    public async Task RevokeUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var connections = await registry.RevokeUserAsync(userId, cancellationToken);
        foreach (var connection in connections)
        {
            var groups = await registry.RemoveSubscriptionsAsync(connection, cancellationToken);
            foreach (var group in groups) await hub.Groups.RemoveFromGroupAsync(connection, group, cancellationToken);
            await hub.Clients.Client(connection).SendAsync("AuthenticationRevoked", cancellationToken: cancellationToken);
        }
    }
}
