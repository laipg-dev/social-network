using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Notifications;
using SocialNetwork.Domain.Notification.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Notifications;

public sealed class NotificationService(AppDbContext db, IRealtimeEventPublisher outbox, IRealtimeNotifier notifier) : INotificationService
{
    public async Task QueueAsync(Guid recipientId, Guid? actorId, string type, string? title, string? content,
        string? referenceType, Guid? referenceId, string deduplicationKey, CancellationToken ct = default)
    {
        if (recipientId == Guid.Empty || actorId == recipientId || string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(deduplicationKey)) return;
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == recipientId && x.IsActive, ct)) return;
        if (actorId is Guid actor && await IsBlockedAsync(recipientId, actor, ct)) return;
        var notification = new Notification
        {
            UserId = recipientId, ActorId = actorId, Type = type.Trim(), Title = title,
            Content = content, ReferenceType = referenceType, ReferenceId = referenceId,
            DeduplicationKey = deduplicationKey, CreatedAt = DateTime.UtcNow
        };
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null;
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Notifications" ("Id", "UserId", "ActorId", "Type", "DeduplicationKey", "Title", "Content", "ReferenceId", "ReferenceType", "IsRead", "CreatedAt", "ReadAt", "SuppressedAt")
            VALUES ({notification.Id}, {notification.UserId}, {notification.ActorId}, {notification.Type}, {notification.DeduplicationKey}, {notification.Title}, {notification.Content}, {notification.ReferenceId}, {notification.ReferenceType}, {notification.IsRead}, {notification.CreatedAt}, {notification.ReadAt}, {notification.SuppressedAt})
            ON CONFLICT ("DeduplicationKey") DO NOTHING
            """, ct);
        if (inserted == 0)
        {
            if (transaction is not null) await transaction.CommitAsync(ct);
            return;
        }
        await outbox.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(), "NotificationCreated", 1, DateTime.UtcNow, null,
            "USER", recipientId.ToString(), new Dictionary<string, object?> { ["notificationId"] = notification.Id, ["type"] = notification.Type }), [recipientId], true), ct);
        await outbox.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(), "UnreadNotificationCountChanged", 1, DateTime.UtcNow, null,
            "USER", recipientId.ToString(), new Dictionary<string, object?> { ["delta"] = 1, ["notificationId"] = notification.Id }), [recipientId], true), ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    public async Task<NotificationPage> GetPageAsync(Guid userId, int page, int pageSize, bool? unreadOnly, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var visible = Visible(userId).AsNoTracking();
        var unreadCount = await visible.CountAsync(x => !x.IsRead, ct);
        var query = unreadOnly == true ? visible.Where(x => !x.IsRead) : visible;
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(x => new NotificationItem(x.Id, x.ActorId, x.Type, x.Title, x.Content,
                x.ReferenceId, x.ReferenceType, x.IsRead, x.CreatedAt, x.ReadAt)).ToListAsync(ct);
        return new(items, page, pageSize, total, unreadCount);
    }

    public Task<NotificationItem?> GetAsync(Guid userId, Guid notificationId, CancellationToken ct = default) =>
        Visible(userId).AsNoTracking().Where(x => x.Id == notificationId)
            .Select(x => new NotificationItem(x.Id, x.ActorId, x.Type, x.Title, x.Content, x.ReferenceId, x.ReferenceType, x.IsRead, x.CreatedAt, x.ReadAt))
            .SingleOrDefaultAsync(ct);

    public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken ct = default) => Visible(userId).CountAsync(x => !x.IsRead, ct);

    public async Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct = default)
    {
        var item = await Visible(userId).SingleOrDefaultAsync(x => x.Id == notificationId, ct);
        if (item is null) return false;
        if (!item.IsRead)
        {
            item.IsRead = true; item.ReadAt = DateTime.UtcNow; await db.SaveChangesAsync(ct);
            await NotifyReadStateAsync(userId, notificationId, ct);
        }
        return true;
    }

    public async Task<int> MarkAllReadAsync(Guid userId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var changed = await Visible(userId).Where(x => !x.IsRead).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsRead, true).SetProperty(x => x.ReadAt, now), ct);
        if (changed > 0)
        {
            await notifier.SendToUserAsync(userId, "NotificationRead", new { all = true, readAtUtc = now }, ct);
            await notifier.SendToUserAsync(userId, "UnreadNotificationCountChanged", new { unreadCount = 0 }, ct);
        }
        return changed;
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid notificationId, CancellationToken ct = default)
    {
        var item = await Visible(userId).SingleOrDefaultAsync(x => x.Id == notificationId, ct);
        if (item is null) return false;
        var changedUnread = !item.IsRead;
        db.Notifications.Remove(item); await db.SaveChangesAsync(ct);
        await notifier.SendToUserAsync(userId, "NotificationDeleted", new { notificationId }, ct);
        if (changedUnread) await notifier.SendToUserAsync(userId, "UnreadNotificationCountChanged", new { unreadCount = await GetUnreadCountAsync(userId, ct) }, ct);
        return true;
    }

    private async Task NotifyReadStateAsync(Guid userId, Guid notificationId, CancellationToken ct)
    {
        await notifier.SendToUserAsync(userId, "NotificationRead", new { notificationId, readAtUtc = DateTime.UtcNow }, ct);
        await notifier.SendToUserAsync(userId, "UnreadNotificationCountChanged", new { unreadCount = await GetUnreadCountAsync(userId, ct) }, ct);
    }

    private IQueryable<Notification> Visible(Guid userId)
    {
        var now = DateTime.UtcNow;
        return db.Notifications.Where(x => x.UserId == userId && x.SuppressedAt == null
            && (x.ActorId == null || !db.UserBlocks.Any(b => (b.BlockerId == userId && b.BlockedId == x.ActorId) || (b.BlockerId == x.ActorId && b.BlockedId == userId)))
            && (x.ReferenceType != "POST" || x.ReferenceId != null && db.Posts.Any(p => p.Id == x.ReferenceId && p.Status == "ACTIVE" && p.QuarantinedAt == null))
            && (x.ReferenceType != "COMMENT" || x.ReferenceId != null && db.Comments.Any(c => c.Id == x.ReferenceId && c.Status == "ACTIVE" && c.QuarantinedAt == null
                && c.Post.Status == "ACTIVE" && c.Post.QuarantinedAt == null))
            && (x.ReferenceType != "FRIEND_REQUEST" || x.ReferenceId != null && db.FriendRequests.Any(f => f.Id == x.ReferenceId
                && (x.Type == "FRIEND_REQUEST_RECEIVED" ? f.Status == "PENDING" || f.Status == "ACCEPTED" : f.Status == "ACCEPTED" || f.Status == "REMOVED")))
            && (x.ReferenceType != "ROOM_MESSAGE" || (x.ReferenceId != null
                && db.RoomMessages.Any(m => m.Id == x.ReferenceId && m.DeletedAt == null && m.QuarantinedAt == null
                    && !db.CommunityBans.Any(b => b.CommunityId == m.Room.CommunityId && b.UserId == m.SenderId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > now))
                    && !db.CommunityBans.Any(b => b.CommunityId == m.Room.CommunityId && b.UserId == userId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > now))
                    && (m.Room.Community.OwnerId == userId || db.CommunityMembers.Any(cm => cm.CommunityId == m.Room.CommunityId && cm.UserId == userId && cm.Status == "ACTIVE"))
                    && (m.Room.IsPublic || m.Room.Community.OwnerId == userId || db.RoomMembers.Any(rm => rm.RoomId == m.RoomId && rm.UserId == userId)
                        || db.CommunityMemberRoles.Any(cmr => cmr.CommunityId == m.Room.CommunityId && cmr.UserId == userId
                            && cmr.Role.Permissions.Any(rp => rp.Permission.Code == "ROOM_MANAGE" || rp.Permission.Code == "ROOM_MEMBER_MANAGE")))))));
    }

    private Task<bool> IsBlockedAsync(Guid first, Guid second, CancellationToken ct) =>
        db.UserBlocks.AnyAsync(x => (x.BlockerId == first && x.BlockedId == second) || (x.BlockerId == second && x.BlockedId == first), ct);
}
