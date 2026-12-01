using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Realtime;

public sealed class PresenceService(AppDbContext db, IRealtimeConnectionRegistry connections, IRealtimeNotifier notifier) : IPresenceService
{
    public async Task ConnectedAsync(Guid userId, string connectionId, DateTime expiresAtUtc, CancellationToken ct = default)
    {
        var changed = await connections.ConnectedAsync(userId, connectionId, expiresAtUtc, ct);
        if (changed) await BroadcastAsync(userId, true, null, ct);
    }

    public async Task DisconnectedAsync(Guid userId, string connectionId, CancellationToken ct = default)
    {
        var changed = await connections.DisconnectedAsync(userId, connectionId, ct);
        if (!changed) return;
        var lastSeen = DateTime.UtcNow;
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user != null) { user.LastSeenAtUtc = lastSeen; await db.SaveChangesAsync(ct); }
        await BroadcastAsync(userId, false, lastSeen, ct);
    }

    public async Task<IReadOnlyCollection<string>> RevokeConnectionsAsync(Guid userId, CancellationToken ct = default)
    {
        var ids = await connections.RevokeUserAsync(userId, ct);
        if (ids.Count == 0) return ids;
        var lastSeen = DateTime.UtcNow;
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user != null) { user.LastSeenAtUtc = lastSeen; await db.SaveChangesAsync(ct); }
        await BroadcastAsync(userId, false, lastSeen, ct);
        return ids;
    }

    public async Task<IReadOnlyList<UserPresence>> GetAuthorizedAsync(Guid requesterId, IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Where(x => x != Guid.Empty).Distinct().OrderBy(x => x).Take(100).ToArray();
        if (ids.Length == 0) return [];
        var blocked = db.UserBlocks.AsNoTracking().Where(x => x.BlockerId == requesterId || x.BlockedId == requesterId)
            .Select(x => x.BlockerId == requesterId ? x.BlockedId : x.BlockerId);
        var friends = db.FriendRequests.AsNoTracking().Where(x => x.Status == "ACCEPTED" &&
            ((x.SenderId == requesterId && ids.Contains(x.ReceiverId)) || (x.ReceiverId == requesterId && ids.Contains(x.SenderId))))
            .Select(x => x.SenderId == requesterId ? x.ReceiverId : x.SenderId);
        var sharedConversation = db.ConversationMembers.AsNoTracking().Where(x => x.UserId == requesterId)
            .SelectMany(x => db.ConversationMembers.Where(m => m.ConversationId == x.ConversationId && ids.Contains(m.UserId)).Select(m => m.UserId));
        var authorized = requesterId == Guid.Empty ? [] : await friends.Concat(sharedConversation).Distinct()
            .Where(id => !blocked.Contains(id)).ToListAsync(ct);
        if (ids.Contains(requesterId)) authorized.Add(requesterId);
        var users = await db.Users.AsNoTracking().Where(x => authorized.Contains(x.Id)).Select(x => new { x.Id, x.LastSeenAtUtc }).ToListAsync(ct);
        var result = new List<UserPresence>(users.Count);
        foreach (var u in users)
        {
            var online = (await connections.GetConnectionsAsync(u.Id, ct)).Count > 0;
            result.Add(new(u.Id, online, online ? null : u.LastSeenAtUtc));
        }
        return result;
    }

    public async Task<IReadOnlyList<UserPresence>> GetConversationAsync(Guid requesterId, Guid conversationId, CancellationToken ct = default)
    {
        var isMember = await db.ConversationMembers.AsNoTracking().AnyAsync(x => x.ConversationId == conversationId && x.UserId == requesterId, ct);
        if (!isMember) throw new KeyNotFoundException("Conversation not found.");
        var ids = await db.ConversationMembers.AsNoTracking().Where(x => x.ConversationId == conversationId && x.UserId != requesterId).Select(x => x.UserId).ToListAsync(ct);
        return await GetAuthorizedAsync(requesterId, ids, ct);
    }

    public async Task<IReadOnlyList<UserPresence>> GetFriendsAsync(Guid requesterId, CancellationToken ct = default)
    {
        var ids = await db.FriendRequests.AsNoTracking().Where(x => x.Status == "ACCEPTED" && (x.SenderId == requesterId || x.ReceiverId == requesterId))
            .Select(x => x.SenderId == requesterId ? x.ReceiverId : x.SenderId).ToListAsync(ct);
        return await GetAuthorizedAsync(requesterId, ids, ct);
    }

    private async Task BroadcastAsync(Guid userId, bool online, DateTime? lastSeen, CancellationToken ct)
    {
        var blocked = db.UserBlocks.AsNoTracking().Where(x => x.BlockerId == userId || x.BlockedId == userId)
            .Select(x => x.BlockerId == userId ? x.BlockedId : x.BlockerId);
        var friends = db.FriendRequests.AsNoTracking().Where(x => x.Status == "ACCEPTED" && (x.SenderId == userId || x.ReceiverId == userId))
            .Select(x => x.SenderId == userId ? x.ReceiverId : x.SenderId);
        var shared = db.ConversationMembers.AsNoTracking().Where(x => x.UserId == userId)
            .SelectMany(x => db.ConversationMembers.Where(m => m.ConversationId == x.ConversationId).Select(m => m.UserId));
        var recipients = await friends.Concat(shared).Distinct().Where(x => x != userId && !blocked.Contains(x)).ToListAsync(ct);
        var payload = new { userId, isOnline = online, lastSeenAtUtc = online ? null : lastSeen };
        await notifier.SendToUsersAsync(recipients, "UserPresenceChanged", payload, ct);
        await notifier.SendToUsersAsync(recipients, online ? "UserOnline" : "UserOffline", payload, ct);
        if (!online) await notifier.SendToUsersAsync(recipients, "UserLastSeenUpdated", payload, ct);
    }
}
