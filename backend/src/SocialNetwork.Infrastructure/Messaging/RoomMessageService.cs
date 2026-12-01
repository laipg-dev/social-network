using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Domain.Notification.Entities;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Application.Notifications;

namespace SocialNetwork.Infrastructure.Messaging;

public sealed class RoomMessageService(AppDbContext db, ICommunityAuthorization auth, IRealtimeEventPublisher realtime, IStorageService storage, INotificationService? notifications = null) : IRoomMessageService
{
    private const int MaxImageBytes = 10 * 1024 * 1024;
    private static readonly Regex MentionPattern = new("(?<![A-Za-z0-9_])@([A-Za-z0-9_]{2,32})", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public async Task<RoomMessageItem> CreateAsync(Guid userId, Guid roomId, CreateRoomMessageRequest request, IReadOnlyList<RoomMessageImage>? images, CancellationToken ct)
    {
        var access = await auth.RequireRoomPermissionAsync(roomId, userId, CommunityPermissions.MessageSend, ct);
        var content = request.Content?.Trim();
        images ??= [];
        if (string.IsNullOrEmpty(content) && images.Count == 0) throw new ValidationException(new Dictionary<string, string[]> { ["content"] = ["A message must contain text or at least one image."] });
        if (content?.Length > 5000) throw new ValidationException(new Dictionary<string, string[]> { ["content"] = ["Message content cannot exceed 5000 characters."] });
        if (images.Count > 5) throw new ValidationException(new Dictionary<string, string[]> { ["images"] = ["A message can contain at most five images."] });
        RoomMessage? parent = null;
        if (request.ReplyToMessageId is Guid requestedParentId)
        {
            parent = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == requestedParentId, ct) ?? throw new NotFoundException("Message", requestedParentId);
            if (parent.RoomId != roomId || parent.ReplyToMessageId != null) throw new BusinessRuleException("Replies must reference a visible top-level message in the same room.");
            if (await IsBlockedPairAsync(userId, parent.SenderId, ct)) throw new ForbiddenException("You cannot reply directly to this member.");
        }
        var uploaded = new List<(string Key, string Type, string Name, long Size)>();
        try
        {
            foreach (var image in images)
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[81920]; int read;
                while ((read = await image.Content.ReadAsync(chunk, ct)) > 0)
                {
                    if (buffer.Length + read > MaxImageBytes) throw new ValidationException(new Dictionary<string, string[]> { ["images"] = ["Each image must be no larger than 10 MiB."] });
                    await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
                }
                var bytes = buffer.ToArray(); var detected = DetectImageType(bytes);
                if (detected is null) throw new ValidationException(new Dictionary<string, string[]> { ["images"] = ["Only valid JPEG, PNG, GIF, or WebP images are accepted."] });
                buffer.Position = 0;
                var safeName = Path.GetFileName(image.FileName);
                var stored = await storage.UploadAsync(new FileUploadRequest(buffer, safeName, detected, bytes.LongLength), "room-message", ct);
                uploaded.Add((stored.StorageKey, detected, safeName.Length > 255 ? safeName[..255] : safeName, bytes.LongLength));
            }
            var message = new RoomMessage { RoomId = roomId, SenderId = userId, Content = content, ReplyToMessageId = parent?.Id };
            foreach (var file in uploaded) message.Attachments.Add(new RoomMessageAttachment { StorageKey = file.Key, FileType = file.Type, FileName = file.Name, FileSize = file.Size });
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var communityId = await db.Rooms.AsNoTracking().Where(x => x.Id == roomId)
                .Select(x => (Guid?)x.CommunityId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Room", roomId);
            await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
            // The initial check above is only an early rejection. Authorization must be current
            // after the same lock used by Ban, while its transaction remains open.
            access = await auth.RequireRoomPermissionAsync(roomId, userId, CommunityPermissions.MessageSend, ct);
            if (request.ReplyToMessageId is Guid parentId)
            {
                parent = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == parentId, ct) ?? throw new NotFoundException("Message", parentId);
                if (parent.RoomId != roomId || parent.ReplyToMessageId != null) throw new BusinessRuleException("Replies must reference a visible top-level message in the same room.");
                if (await IsBlockedPairAsync(userId, parent.SenderId, ct)) throw new ForbiddenException("You cannot reply directly to this member.");
            }
            db.RoomMessages.Add(message); await db.SaveChangesAsync(ct);
            var recipients = await RecipientsAsync(roomId, access.CanView, ct);
            await realtime.EnqueueDurableAsync(Delivery("MessageCreated", roomId, message.Id, userId, content, recipients), ct);
            await CreateNotificationsAsync(message, parent, content, ct);
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return await MapAsync(message, ct);
        }
        catch
        {
            foreach (var file in uploaded) { try { await storage.DeleteAsync(file.Key, CancellationToken.None); } catch { /* cleanup is best effort; storage operation already failed */ } }
            throw;
        }
    }

    public async Task<RoomMessagePage> HistoryAsync(Guid userId, Guid roomId, DateTime? beforeCreatedAt, Guid? beforeId, int limit, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        limit = Math.Clamp(limit, 1, 100);
        var query = VisibleMessages().Where(x => x.RoomId == roomId);
        if (beforeCreatedAt.HasValue && beforeId.HasValue)
            query = query.Where(x => x.CreatedAt < beforeCreatedAt.Value || (x.CreatedAt == beforeCreatedAt.Value && x.Id.CompareTo(beforeId.Value) < 0));
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var mapped = await MapManyAsync(rows, ct);
        var cursor = hasMore && rows.Count > 0 ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"{rows[^1].CreatedAt:O}|{rows[^1].Id}")) : null;
        return new(mapped, cursor);
    }

    public async Task<RoomMessageItem> GetAsync(Guid userId, Guid roomId, Guid messageId, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Message", messageId);
        var message = await VisibleMessages().SingleOrDefaultAsync(x => x.RoomId == roomId && x.Id == messageId, ct)
            ?? throw new NotFoundException("Message", messageId);
        return await MapAsync(message, ct);
    }

    public async Task<RoomMessageItem> EditAsync(Guid userId, Guid messageId, UpdateRoomMessageRequest request, CancellationToken ct)
    {
        var content = request.Content?.Trim();
        if (string.IsNullOrEmpty(content) || content.Length > 5000) throw new ValidationException(new Dictionary<string, string[]> { ["content"] = ["Message content must contain 1 to 5000 characters."] });
        var initial = await VisibleMessages().AsNoTracking().SingleOrDefaultAsync(x => x.Id == messageId, ct)
            ?? throw new NotFoundException("Message", messageId);
        await auth.RequireRoomPermissionAsync(initial.RoomId, userId, CommunityPermissions.MessageSend, ct);
        if (initial.SenderId != userId && await IsBlockedPairAsync(userId, initial.SenderId, ct)) throw new ForbiddenException("Direct interactions with this member are unavailable.");
        if (initial.SenderId != userId) throw new ForbiddenException("Only the message author can edit the message.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var communityId = await GetMessageCommunityIdAsync(messageId, ct);
        await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
        var message = await LoadVisibleMessageAfterLockAsync(messageId, ct);
        await auth.RequireRoomPermissionAsync(message.RoomId, userId, CommunityPermissions.MessageSend, ct);
        if (message.SenderId != userId && await IsBlockedPairAsync(userId, message.SenderId, ct)) throw new ForbiddenException("Direct interactions with this member are unavailable.");
        if (message.SenderId != userId) throw new ForbiddenException("Only the message author can edit the message.");
        message.Content = content; message.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var recipients = await RecipientsAsync(message.RoomId, true, ct);
        await realtime.EnqueueDurableAsync(Delivery("MessageUpdated", message.RoomId, message.Id, userId, content, recipients), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await MapAsync(message, ct);
    }

    public async Task<string> GetAttachmentUrlAsync(Guid userId, Guid attachmentId, Uri requestBaseUri, CancellationToken ct)
    {
        var attachment = await db.RoomMessageAttachments.AsNoTracking().Include(x => x.RoomMessage).ThenInclude(x => x.Room)
            .SingleOrDefaultAsync(x => x.Id == attachmentId && x.StorageKey != null && x.RoomMessage.DeletedAt == null && x.RoomMessage.QuarantinedAt == null, ct)
            ?? throw new NotFoundException("Media", attachmentId);
        if (!(await auth.GetRoomAccessAsync(attachment.RoomMessage.RoomId, userId, ct)).CanView) throw new NotFoundException("Media", attachmentId);
        if (await db.CommunityBans.AnyAsync(x => x.CommunityId == attachment.RoomMessage.Room.CommunityId && x.UserId == attachment.RoomMessage.SenderId && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), ct)) throw new NotFoundException("Media", attachmentId);
        var signed = await storage.CreateSignedUrlAsync(attachment.StorageKey!, requestBaseUri, ct);
        return signed.Url;
    }

    private static string? DetectImageType(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff) return "image/jpeg";
        if (b.Length >= 8 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        if (b.Length >= 6 && (Encoding.ASCII.GetString(b, 0, 6) is "GIF87a" or "GIF89a")) return "image/gif";
        if (b.Length >= 12 && Encoding.ASCII.GetString(b, 0, 4) == "RIFF" && Encoding.ASCII.GetString(b, 8, 4) == "WEBP") return "image/webp";
        return null;
    }

    public async Task DeleteAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var initial = await VisibleMessages().AsNoTracking().SingleOrDefaultAsync(x => x.Id == messageId, ct)
            ?? throw new NotFoundException("Message", messageId);
        var initialAccess = await auth.GetRoomAccessAsync(initial.RoomId, userId, ct);
        if (!initialAccess.CanView) throw new NotFoundException("Message", messageId);
        var initialDeletePermission = initial.SenderId == userId ? CommunityPermissions.MessageDeleteOwn : CommunityPermissions.MessageDeleteAny;
        if (!initialAccess.Permissions.Contains(initialDeletePermission)) throw new ForbiddenException("You cannot delete this message.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var communityId = await GetMessageCommunityIdAsync(messageId, ct);
        await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
        var message = await LoadVisibleMessageAfterLockAsync(messageId, ct);
        var access = await auth.GetRoomAccessAsync(message.RoomId, userId, ct);
        if (!access.CanView) throw new NotFoundException("Message", messageId);
        var deletePermission = message.SenderId == userId ? CommunityPermissions.MessageDeleteOwn : CommunityPermissions.MessageDeleteAny;
        if (!access.Permissions.Contains(deletePermission)) throw new ForbiddenException("You cannot delete this message.");
        message.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var recipients = await RecipientsAsync(message.RoomId, true, ct);
        await realtime.EnqueueDurableAsync(Delivery("MessageDeleted", message.RoomId, message.Id, userId, null, recipients), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<Guid> GetMessageCommunityIdAsync(Guid messageId, CancellationToken ct)
    {
        return await db.RoomMessages.AsNoTracking()
            .Where(x => x.Id == messageId)
            .Select(x => (Guid?)x.Room.CommunityId)
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Message", messageId);
    }

    private async Task<RoomMessage> LoadVisibleMessageAfterLockAsync(Guid messageId, CancellationToken ct)
    {
        // Discard any earlier tracked instance so the post-lock read is the source of truth.
        foreach (var entry in db.ChangeTracker.Entries<RoomMessage>().Where(x => x.Entity.Id == messageId).ToArray())
            entry.State = EntityState.Detached;
        var message = await VisibleMessages().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == messageId, ct)
            ?? throw new NotFoundException("Message", messageId);
        db.RoomMessages.Attach(message);
        return message;
    }

    public async Task SetReactionAsync(Guid userId, Guid messageId, string? type, CancellationToken ct)
    {
        var message = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == messageId, ct) ?? throw new NotFoundException("Message", messageId);
        await auth.RequireRoomPermissionAsync(message.RoomId, userId, CommunityPermissions.MessageSend, ct);
        if (message.SenderId != userId && await IsBlockedPairAsync(userId, message.SenderId, ct)) throw new ForbiddenException("Direct interactions with this member are unavailable.");
        if (!string.IsNullOrWhiteSpace(type))
        {
            type = type.Trim().ToUpperInvariant();
            if (type.Length > 20 || type.Any(c => !char.IsLetterOrDigit(c) && c != '_')) throw new ValidationException(new Dictionary<string, string[]> { ["type"] = ["Reaction type is invalid."] });
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var communityId = await db.Rooms.AsNoTracking().Where(x => x.Id == message.RoomId)
            .Select(x => (Guid?)x.CommunityId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Room", message.RoomId);
        await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
        message = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == messageId, ct) ?? throw new NotFoundException("Message", messageId);
        await auth.RequireRoomPermissionAsync(message.RoomId, userId, CommunityPermissions.MessageSend, ct);
        if (message.SenderId != userId && await IsBlockedPairAsync(userId, message.SenderId, ct)) throw new ForbiddenException("Direct interactions with this member are unavailable.");
        int affected;
        if (string.IsNullOrWhiteSpace(type))
            affected = await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"RoomMessageReactions\" WHERE \"MessageId\" = {messageId} AND \"UserId\" = {userId}", ct);
        else
        {
            affected = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "RoomMessageReactions" ("MessageId", "UserId", "Type", "CreatedAt", "QuarantinedAt")
                VALUES ({messageId}, {userId}, {type}, {DateTime.UtcNow}, NULL)
                ON CONFLICT ("MessageId", "UserId") DO UPDATE SET
                    "Type" = EXCLUDED."Type", "QuarantinedAt" = NULL
                WHERE "RoomMessageReactions"."Type" IS DISTINCT FROM EXCLUDED."Type"
                   OR "RoomMessageReactions"."QuarantinedAt" IS NOT NULL
                """, ct);
        }
        if (affected == 0) { await tx.CommitAsync(ct); return; }
        var recipients = await RecipientsAsync(message.RoomId, true, ct);
        await realtime.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(), "ReactionUpdated", 1, DateTime.UtcNow, null, "ROOM", message.RoomId.ToString(),
            new Dictionary<string, object?> { ["messageId"] = messageId, ["userId"] = userId, ["type"] = type }), recipients, true), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    public async Task PinAsync(Guid userId, Guid messageId, bool pinned, CancellationToken ct)
    {
        var message = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == messageId, ct) ?? throw new NotFoundException("Message", messageId);
        var roomAccess = await auth.GetRoomAccessAsync(message.RoomId, userId, ct);
        if (!roomAccess.CanView) throw new NotFoundException("Message", messageId);
        if (!roomAccess.Permissions.Contains(CommunityPermissions.MessagePin)) throw new ForbiddenException("You cannot manage room pins.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var communityId = await db.Rooms.AsNoTracking().Where(x => x.Id == message.RoomId)
            .Select(x => (Guid?)x.CommunityId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Room", message.RoomId);
        await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
        message = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == messageId, ct) ?? throw new NotFoundException("Message", messageId);
        roomAccess = await auth.GetRoomAccessAsync(message.RoomId, userId, ct);
        if (!roomAccess.CanView) throw new NotFoundException("Message", messageId);
        if (!roomAccess.Permissions.Contains(CommunityPermissions.MessagePin)) throw new ForbiddenException("You cannot manage room pins.");
        // PostgreSQL advisory transaction lock serializes the per-room limit across concurrent writers.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({message.RoomId.GetHashCode()})", ct);
        var pin = await db.RoomMessagePins.SingleOrDefaultAsync(x => x.RoomId == message.RoomId && x.MessageId == messageId, ct);
        var changed = false;
        if (pinned)
        {
            if (pin is null)
            {
                if (await db.RoomMessagePins.CountAsync(x => x.RoomId == message.RoomId && x.RemovedAt == null && x.QuarantinedAt == null, ct) >= 10) throw new BusinessRuleException("A room can have at most 10 active pins.");
                db.RoomMessagePins.Add(new RoomMessagePin { RoomId = message.RoomId, MessageId = messageId, PinnedById = userId });
                changed = true;
            }
            else if (pin.RemovedAt != null || pin.QuarantinedAt != null) { pin.RemovedAt = null; pin.QuarantinedAt = null; pin.PinnedById = userId; pin.PinnedAt = DateTime.UtcNow; changed = true; }
        }
        else if (pin is not null && pin.RemovedAt == null) { pin.RemovedAt = DateTime.UtcNow; changed = true; }
        if (!changed) { await tx.CommitAsync(ct); return; }
        await db.SaveChangesAsync(ct);
        var recipients = await RecipientsAsync(message.RoomId, true, ct);
        await realtime.EnqueueDurableAsync(Delivery(pinned ? "MessagePinned" : "MessageUnpinned", message.RoomId, messageId, userId, null, recipients), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<RoomMessageItem>> GetPinsAsync(Guid userId, Guid roomId, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        var rows = await VisibleMessages().Where(x => x.RoomId == roomId && db.RoomMessagePins.Any(p => p.MessageId == x.Id && p.RoomId == roomId && p.RemovedAt == null && p.QuarantinedAt == null))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(ct);
        return await MapManyAsync(rows, ct);
    }

    public async Task MarkReadAsync(Guid userId, Guid roomId, Guid messageId, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var communityId = await db.Rooms.AsNoTracking().Where(x => x.Id == roomId)
            .Select(x => (Guid?)x.CommunityId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Room", roomId);
        await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
        // Membership, Ban, and Room grant mutations use the same Community-row lock.
        // Recheck access and message visibility after taking it so a request that began
        // before revocation cannot write read state after revocation commits.
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        var msg = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == messageId && x.RoomId == roomId, ct)
            ?? throw new NotFoundException("Message", messageId);
        var affected = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "RoomReadStates" ("RoomId", "UserId", "LastReadMessageId", "LastReadCreatedAt", "UpdatedAt")
            VALUES ({roomId}, {userId}, {msg.Id}, {msg.CreatedAt}, {now})
            ON CONFLICT ("RoomId", "UserId") DO UPDATE SET
                "LastReadMessageId" = EXCLUDED."LastReadMessageId",
                "LastReadCreatedAt" = EXCLUDED."LastReadCreatedAt",
                "UpdatedAt" = EXCLUDED."UpdatedAt"
            WHERE "RoomReadStates"."LastReadCreatedAt" IS NULL
               OR ("RoomReadStates"."LastReadCreatedAt", "RoomReadStates"."LastReadMessageId")
                  < (EXCLUDED."LastReadCreatedAt", EXCLUDED."LastReadMessageId")
            """, ct);
        if (affected > 0)
        {
            var recipients = await RecipientsAsync(roomId, true, ct);
            await realtime.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(), "RoomReadStateUpdated", 1, now, null, "ROOM", roomId.ToString(),
                new Dictionary<string, object?> { ["userId"] = userId, ["messageId"] = msg.Id, ["readAt"] = now }), recipients, true), ct);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<int> UnreadCountAsync(Guid userId, Guid roomId, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var communityId = await db.Rooms.AsNoTracking().Where(x => x.Id == roomId)
            .Select(x => (Guid?)x.CommunityId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Room", roomId);
        await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        var state = await db.RoomReadStates.AsNoTracking().SingleOrDefaultAsync(x => x.RoomId == roomId && x.UserId == userId, ct);
        var query = VisibleMessages().Where(x => x.RoomId == roomId && x.SenderId != userId);
        if (state?.LastReadCreatedAt is DateTime time)
        {
            // PostgreSQL orders UUIDs with its native UUID operators. Keep this tie-break
            // consistent with the message ordering and the tuple comparison in MarkReadAsync.
            query = state.LastReadMessageId is Guid lastReadMessageId
                ? query.Where(x => x.CreatedAt > time || (x.CreatedAt == time && x.Id > lastReadMessageId))
                : query.Where(x => x.CreatedAt >= time);
        }
        var count = await query.CountAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }

    public async Task<RoomMessageSearchPage> SearchAsync(Guid userId, Guid roomId, string query, DateTime? beforeCreatedAt, Guid? beforeId, int limit, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        query = query.Trim(); if (query.Length < 2) throw new ValidationException(new Dictionary<string, string[]> { ["query"] = ["Search query must contain at least two characters."] });
        limit = Math.Clamp(limit, 1, 100);
        var search = VisibleMessages().Where(x => x.RoomId == roomId && x.Content != null && EF.Functions.ILike(x.Content, $"%{EscapeLike(query)}%"));
        if (beforeCreatedAt.HasValue && beforeId.HasValue)
            search = search.Where(x => x.CreatedAt < beforeCreatedAt.Value || (x.CreatedAt == beforeCreatedAt.Value && x.Id.CompareTo(beforeId.Value) < 0));
        var items = await search.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(limit + 1).ToListAsync(ct);
        var hasMore = items.Count > limit; if (hasMore) items.RemoveAt(items.Count - 1);
        var page = await MapManyAsync(items, ct);
        var cursor = hasMore && items.Count > 0 ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"{items[^1].CreatedAt:O}|{items[^1].Id}")) : null;
        return new(page, cursor);
    }

    public async Task RestoreAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var message = await db.RoomMessages.Include(x => x.Room)
            .SingleOrDefaultAsync(x => x.Id == messageId && x.QuarantinedAt != null && x.DeletedAt == null, ct)
            ?? throw new NotFoundException("Quarantined message", messageId);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommunityTransactionLock.AcquireAsync(db, message.Room.CommunityId, ct);
        message = await db.RoomMessages.Include(x => x.Room)
            .SingleOrDefaultAsync(x => x.Id == messageId && x.QuarantinedAt != null && x.DeletedAt == null, ct)
            ?? throw new NotFoundException("Quarantined message", messageId);
        await auth.RequireCommunityPermissionAsync(message.Room.CommunityId, userId, CommunityPermissions.CommunityMemberManage, ct);
        if (await db.CommunityBans.AnyAsync(x => x.CommunityId == message.Room.CommunityId && x.UserId == message.SenderId && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), ct))
            throw new BusinessRuleException("A message cannot be restored while its author is banned from this community.");
        message.QuarantinedAt = null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private IQueryable<RoomMessage> VisibleMessages() => db.RoomMessages.Where(x => x.DeletedAt == null && x.QuarantinedAt == null
        && !db.CommunityBans.Any(b => b.CommunityId == x.Room.CommunityId && b.UserId == x.SenderId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));
    private async Task<IReadOnlyCollection<Guid>> RecipientsAsync(Guid roomId, bool canView, CancellationToken ct)
    {
        var room = await db.Rooms.Where(x => x.Id == roomId).Select(x => new { x.IsPublic, x.CommunityId }).SingleAsync(ct);
        var members = db.CommunityMembers.Where(x => x.CommunityId == room.CommunityId && x.Status == CommunityMemberStatus.Active
            && !db.CommunityBans.Any(b => b.CommunityId == room.CommunityId && b.UserId == x.UserId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));
        if (!room.IsPublic) members = members.Where(x => db.RoomMembers.Any(m => m.RoomId == roomId && m.UserId == x.UserId)
            || db.Communities.Any(c => c.Id == room.CommunityId && c.OwnerId == x.UserId)
            || db.CommunityMemberRoles.Where(r => r.CommunityId == room.CommunityId && r.UserId == x.UserId).SelectMany(r => r.Role.Permissions)
                .Any(p => p.Permission.Code == "ROOM_MANAGE" || p.Permission.Code == "ROOM_MEMBER_MANAGE"));
        var ids = await members.Select(x => x.UserId).ToListAsync(ct);
        var ownerId = await db.Communities.Where(x => x.Id == room.CommunityId).Select(x => x.OwnerId).SingleOrDefaultAsync(ct);
        if (ownerId != Guid.Empty && !await db.CommunityBans.AnyAsync(x => x.CommunityId == room.CommunityId && x.UserId == ownerId && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), ct)) ids.Add(ownerId);
        return ids.Distinct().ToArray();
    }
    private static RealtimeDelivery Delivery(string type, Guid roomId, Guid id, Guid actor, string? content, IReadOnlyCollection<Guid> recipients) => new(
        new RealtimeEvent(Guid.NewGuid(), type, 1, DateTime.UtcNow, null, "ROOM", roomId.ToString(), new Dictionary<string, object?> { ["id"] = id, ["actorId"] = actor, ["content"] = content }), recipients, true);
    private async Task<RoomMessageItem> MapAsync(RoomMessage message, CancellationToken ct)
    {
        return (await MapManyAsync([message], ct))[0];
    }
    private async Task<IReadOnlyList<RoomMessageItem>> MapManyAsync(IReadOnlyCollection<RoomMessage> messages, CancellationToken ct)
    {
        if (messages.Count == 0) return [];
        var ids = messages.Select(x => x.Id).ToArray();
        var reactionRows = await db.RoomMessageReactions.AsNoTracking().Where(x => ids.Contains(x.MessageId) && x.QuarantinedAt == null)
            .GroupBy(x => new { x.MessageId, x.Type }).Select(g => new { g.Key.MessageId, g.Key.Type, Count = g.Count() }).ToListAsync(ct);
        var attachmentRows = await db.RoomMessageAttachments.AsNoTracking().Where(x => ids.Contains(x.RoomMessageId) && x.StorageKey != null)
            .Select(x => new { x.RoomMessageId, x.Id }).ToListAsync(ct);
        return messages.Select(message => new RoomMessageItem(message.Id, message.RoomId, message.SenderId, message.Content, message.ReplyToMessageId,
            message.CreatedAt, message.UpdatedAt,
            reactionRows.Where(x => x.MessageId == message.Id).ToDictionary(x => x.Type, x => x.Count),
            attachmentRows.Where(x => x.RoomMessageId == message.Id).Select(x => x.Id).ToArray())).ToArray();
    }
    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private Task<bool> IsBlockedPairAsync(Guid first, Guid second, CancellationToken ct) =>
        db.UserBlocks.AnyAsync(x => (x.BlockerId == first && x.BlockedId == second) || (x.BlockerId == second && x.BlockedId == first), ct);

    private async Task CreateNotificationsAsync(RoomMessage message, RoomMessage? parent, string? content, CancellationToken ct)
    {
        var roomCommunity = await db.Rooms.Where(x => x.Id == message.RoomId).Select(x => x.CommunityId).SingleAsync(ct);
        var mentionedNames = string.IsNullOrEmpty(content) ? [] : MentionPattern.Matches(content).Select(x => x.Groups[1].Value.ToLowerInvariant()).Distinct().ToArray();
        var mentioned = mentionedNames.Length == 0 ? [] : await db.Users.Where(x => x.IsActive && mentionedNames.Contains(x.Username.ToLower())).Select(x => new { x.Id, x.Username }).ToListAsync(ct);
        var targets = new Dictionary<Guid, string>();
        foreach (var target in mentioned)
            if (target.Id != message.SenderId && await CanNotifyAsync(roomCommunity, message.RoomId, message.SenderId, target.Id, ct)) targets[target.Id] = "ROOM_MENTION";
        if (parent is not null && parent.SenderId != message.SenderId && !targets.ContainsKey(parent.SenderId)
            && await CanNotifyAsync(roomCommunity, message.RoomId, message.SenderId, parent.SenderId, ct)) targets[parent.SenderId] = "ROOM_REPLY";

        foreach (var target in targets)
        {
            if (notifications is null)
            {
                if (await db.Notifications.AnyAsync(x => x.UserId == target.Key && x.ActorId == message.SenderId && x.Type == target.Value && x.ReferenceType == "ROOM_MESSAGE" && x.ReferenceId == message.Id, ct)) continue;
                var legacy = new Notification { UserId = target.Key, ActorId = message.SenderId, Type = target.Value,
                    Title = target.Value == "ROOM_MENTION" ? "You were mentioned" : "Someone replied to your message",
                    Content = target.Value == "ROOM_MENTION" ? "You were mentioned in a room message." : "Someone replied to your room message.",
                    ReferenceId = message.Id, ReferenceType = "ROOM_MESSAGE" };
                db.Notifications.Add(legacy);
                await realtime.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(), "NotificationCreated", 1, DateTime.UtcNow, null,
                    "ROOM", message.RoomId.ToString(), new Dictionary<string, object?> { ["notificationId"] = legacy.Id, ["type"] = legacy.Type }), [target.Key], true), ct);
                continue;
            }
            await notifications.QueueAsync(target.Key, message.SenderId, target.Value,
                target.Value == "ROOM_MENTION" ? "You were mentioned" : "Someone replied to your message",
                target.Value == "ROOM_MENTION" ? "You were mentioned in a room message." : "Someone replied to your room message.",
                "ROOM_MESSAGE", message.Id, $"room-message:{message.Id}:{target.Key}:{target.Value}", ct);
        }
    }

    private async Task<bool> CanNotifyAsync(Guid communityId, Guid roomId, Guid actorId, Guid targetId, CancellationToken ct)
    {
        var membership = await auth.GetAccessAsync(communityId, targetId, ct);
        if (!membership.IsMember || await IsBlockedPairAsync(actorId, targetId, ct)) return false;
        return (await auth.GetRoomAccessAsync(roomId, targetId, ct)).CanView;
    }
}
