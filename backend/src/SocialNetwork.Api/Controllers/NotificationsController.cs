using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Notifications;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Notification.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize, Route("api/notifications")]
public sealed class NotificationsController(AppDbContext db, ICurrentUser currentUser, INotificationService? service = null) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default, [FromQuery] bool? unreadOnly = null)
    {
        if (service is not null) return Ok(await service.GetPageAsync(currentUser.UserId, page, pageSize, unreadOnly, cancellationToken));
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = VisibleNotifications(currentUser.UserId).AsNoTracking();
        var unread = await query.CountAsync(x => !x.IsRead, cancellationToken);
        if (unreadOnly == true) query = query.Where(x => !x.IsRead);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.ActorId, x.Type, x.Title, x.Content, x.ReferenceId, x.ReferenceType, x.IsRead, x.CreatedAt, x.ReadAt })
            .ToListAsync(cancellationToken);
        return Ok(new { items, page, pageSize, totalCount = total, unreadCount = unread });
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) =>
        Ok(new { unreadCount = service is not null ? await service.GetUnreadCountAsync(currentUser.UserId, ct) : await VisibleNotifications(currentUser.UserId).CountAsync(x => !x.IsRead, ct) });

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetOne(Guid id, CancellationToken ct)
    {
        var item = service is not null ? await service.GetAsync(currentUser.UserId, id, ct) : await VisibleNotifications(currentUser.UserId).AsNoTracking()
            .Where(x => x.Id == id).Select(x => new NotificationItem(x.Id, x.ActorId, x.Type, x.Title, x.Content, x.ReferenceId, x.ReferenceType, x.IsRead, x.CreatedAt, x.ReadAt)).SingleOrDefaultAsync(ct);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPatch("{id:guid}/read"), HttpPut("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        if (service is not null) return await service.MarkReadAsync(currentUser.UserId, id, ct) ? NoContent() : NotFound();
        var notification = await VisibleNotifications(currentUser.UserId).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (notification is null) return NotFound();
        if (!notification.IsRead) { notification.IsRead = true; notification.ReadAt = DateTime.UtcNow; await db.SaveChangesAsync(ct); }
        return NoContent();
    }

    [HttpPatch("read-all"), HttpPut("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        if (service is not null) await service.MarkAllReadAsync(currentUser.UserId, ct);
        else
        {
            var now = DateTime.UtcNow;
            var unread = await VisibleNotifications(currentUser.UserId).Where(x => !x.IsRead).ToListAsync(ct);
            foreach (var notification in unread) { notification.IsRead = true; notification.ReadAt = now; }
            if (unread.Count > 0) await db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (service is not null) return await service.DeleteAsync(currentUser.UserId, id, ct) ? NoContent() : NotFound();
        var notification = await VisibleNotifications(currentUser.UserId).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (notification is null) return NotFound();
        db.Notifications.Remove(notification); await db.SaveChangesAsync(ct); return NoContent();
    }

    private IQueryable<Notification> VisibleNotifications(Guid userId)
    {
        var now = DateTime.UtcNow;
        return db.Notifications.Where(x => x.UserId == userId && x.SuppressedAt == null
            && (x.ActorId == null || !db.UserBlocks.Any(b => (b.BlockerId == userId && b.BlockedId == x.ActorId) || (b.BlockerId == x.ActorId && b.BlockedId == userId)))
            && (x.ReferenceType != "ROOM_MESSAGE" || (x.ReferenceId != null
                && db.RoomMessages.Any(m => m.Id == x.ReferenceId && m.DeletedAt == null && m.QuarantinedAt == null
                    && !db.CommunityBans.Any(b => b.CommunityId == m.Room.CommunityId && b.UserId == m.SenderId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > now))
                    && !db.CommunityBans.Any(b => b.CommunityId == m.Room.CommunityId && b.UserId == userId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > now))
                    && (m.Room.Community.OwnerId == userId || db.CommunityMembers.Any(cm => cm.CommunityId == m.Room.CommunityId && cm.UserId == userId && cm.Status == "ACTIVE"))
                    && (m.Room.IsPublic || m.Room.Community.OwnerId == userId || db.RoomMembers.Any(rm => rm.RoomId == m.RoomId && rm.UserId == userId)
                        || db.CommunityMemberRoles.Any(cmr => cmr.CommunityId == m.Room.CommunityId && cmr.UserId == userId
                            && cmr.Role.Permissions.Any(rp => rp.Permission.Code == CommunityPermissions.RoomManage || rp.Permission.Code == CommunityPermissions.RoomMemberManage)))))));
    }
}
