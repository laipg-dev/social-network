using System.Text;
using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Application.Content.Communities;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Application.Content.Messaging.RoomMessages;

namespace SocialNetwork.Infrastructure.Messaging;

public sealed class RoomMessageService(AppDbContext db, ICommunityAuthorization auth, IRealtimeEventPublisher realtime, IStorageService storage, ILogger<RoomMessageService>? logger = null, IAiSecretaryQueue? aiQueue = null) : IRoomMessageService
{
    private const int MaxImageBytes = 10 * 1024 * 1024;
    public async Task<RoomMessageItem> CreateAsync(Guid userId, Guid roomId, CreateRoomMessageRequest request, IReadOnlyList<RoomMessageImage>? images, CancellationToken ct)
    {
        using var timing = new OperationTiming(logger, "Message.Create", roomId);
        var uploaded = new List<(string Key, string Type, string Name, long Size)>();
        try
        {
            timing.Start("Authorization.Initial");
            var access = await RequireCanCreateMessageAsync(roomId, userId, ct);
            timing.Stop();

            timing.Start("Validation");
            var content = request.Content?.Trim();
            images ??= [];
            if (string.IsNullOrEmpty(content) && images.Count == 0) throw new ValidationException(new Dictionary<string, string[]> { ["content"] = ["A message must contain text or at least one image."] });
            if (content?.Length > 5000) throw new ValidationException(new Dictionary<string, string[]> { ["content"] = ["Message content cannot exceed 5000 characters."] });
            if (images.Count > 5) throw new ValidationException(new Dictionary<string, string[]> { ["images"] = ["A message can contain at most five images."] });
            timing.Stop();

            RoomMessage? parent = null;
            if (request.ReplyToMessageId is Guid requestedParentId)
            {
                timing.Start("Database.ReplyPreflight");
                parent = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == requestedParentId, ct) ?? throw new NotFoundException("Message", requestedParentId);
                if (parent.RoomId != roomId || parent.ReplyToMessageId != null) throw new BusinessRuleException("Replies must reference a visible top-level message in the same room.");
                if (await IsBlockedPairAsync(userId, parent.SenderId, ct)) throw new ForbiddenException("You cannot reply directly to this member.");
                timing.Stop();
            }

            timing.Start("Storage.AttachmentUpload");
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
            timing.Stop();

            var message = new RoomMessage { RoomId = roomId, SenderId = userId, Content = content, ReplyToMessageId = parent?.Id };
            timing.SetMessageId(message.Id);
            foreach (var file in uploaded) message.Attachments.Add(new RoomMessageAttachment { StorageKey = file.Key, FileType = file.Type, FileName = file.Name, FileSize = file.Size });
            timing.Start("Database.TransactionBegin");
            await using var tx = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(ct)
                : null;

            timing.Stop();
            Guid communityId;
            if (db.Database.IsRelational())
            {
                timing.Start("Lock.Wait");
                var roomLock = await CommunityTransactionLock.AcquireForRoomAsync(db, roomId, ct);
                communityId = roomLock?.CommunityId ?? throw new NotFoundException("Room", roomId);
                timing.Stop();
            }
            else
            {
                timing.Start("Database.RoomCommunityLookup");
                communityId = await db.Rooms.AsNoTracking().Where(x => x.Id == roomId)
                    .Select(x => (Guid?)x.CommunityId).SingleOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Room", roomId);
                timing.Stop();
            }
            // The initial check above is only an early rejection. Authorization must be current
            // after the same lock used by Ban, while its transaction remains open.
            timing.Start("Authorization.Revalidate");
            access = await RequireCanCreateMessageAsync(roomId, userId, ct);
            timing.Stop();
            if (request.ReplyToMessageId is Guid parentId)
            {
                timing.Start("Database.ReplyRevalidation");
                parent = await VisibleMessages().SingleOrDefaultAsync(x => x.Id == parentId, ct) ?? throw new NotFoundException("Message", parentId);
                if (parent.RoomId != roomId || parent.ReplyToMessageId != null) throw new BusinessRuleException("Replies must reference a visible top-level message in the same room.");
                if (await IsBlockedPairAsync(userId, parent.SenderId, ct)) throw new ForbiddenException("You cannot reply directly to this member.");
                timing.Stop();
            }

            db.RoomMessages.Add(message);

            timing.Start("Database.RecipientLookup");
            var recipients = await RecipientsAsync(roomId, communityId, access.IsPublic, ct);
            timing.Stop();

            timing.Start("Realtime.OutboxEnqueue");
            var senderName = await GetUserNameAsync(userId, ct);
            var replyToSenderName = parent is null ? null : await GetUserNameAsync(parent.SenderId, ct);
            var replyToHasAttachments = parent is not null
                && await db.RoomMessageAttachments.AnyAsync(x => x.RoomMessageId == parent.Id && x.StorageKey != null, ct);
            await realtime.EnqueueDurableAsync(MessageCreatedDelivery(
                message, parent?.Content, senderName, replyToSenderName, replyToHasAttachments, recipients), ct);
            timing.Stop();

            timing.Start("Database.SavePendingChanges");
            await db.SaveChangesAsync(ct);
            timing.Stop();

            timing.Start("Database.Commit");
            if (tx is not null) await tx.CommitAsync(ct);
            timing.Stop();

            timing.Complete();
            if (!message.IsAiBot && aiQueue is not null && !string.IsNullOrWhiteSpace(content))
            {
                if (AiMention.TryExtract(content, out var question))
                {
                    if (!aiQueue.TryEnqueue(new AiSecretaryRequest(roomId, userId, message.Id, question)))
                    {
                        logger?.LogWarning("AI secretary queue is full; request from user {UserId} for room {RoomId} was rejected", userId, roomId);
                        await realtime.PublishTransientAsync(new RealtimeDelivery(
                            new RealtimeEvent(Guid.NewGuid(), "AiFinished", 1, DateTime.UtcNow, null, "ROOM", roomId.ToString(),
                                new Dictionary<string, object?> { ["roomId"] = roomId, ["requestingUserId"] = userId, ["isTyping"] = false, ["error"] = true }),
                            recipients, false), ct);
                    }
                }
            }
            return await MapAsync(message, userId, ct);
        }
        catch
        {
            timing.Start("Storage.Compensation");
            foreach (var file in uploaded) { try { await storage.DeleteAsync(file.Key, CancellationToken.None); } catch { /* cleanup is best effort; storage operation already failed */ } }
            throw;
        }
    }

    private async Task<RoomAccess> RequireCanCreateMessageAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        var access = await auth.GetRoomAccessAsync(roomId, userId, ct);
        var roomType = access.RoomType;
        if (roomType is null)
        {
            roomType = await db.Rooms.AsNoTracking()
                .Where(x => x.Id == roomId)
                .Select(x => x.Type)
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Room", roomId);
        }
        if (!access.CanView) throw new NotFoundException("Room", roomId);

        if (roomType == RoomType.Voice)
            throw new ForbiddenException("Room messages are not available in voice rooms.");

        if (roomType == RoomType.Announcement
            && !access.Permissions.Contains(CommunityPermissions.MessageSend, StringComparer.Ordinal))
            throw new ForbiddenException("You do not have permission to publish announcements in this room.");

        if (roomType != RoomType.Text && roomType != RoomType.Announcement)
            throw new BusinessRuleException("This room type does not support messages.");

        return access;
    }

    public async Task<RoomMessagePage> HistoryAsync(Guid userId, Guid roomId, DateTime? beforeCreatedAt, Guid? beforeId, int limit, CancellationToken ct)
    {
        using var timing = new OperationTiming(logger, "Message.History", roomId);
        timing.Start("Authorization");
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        timing.Stop();
        limit = Math.Clamp(limit, 1, 100);
        var query = VisibleMessages().Where(x => x.RoomId == roomId);
        if (beforeCreatedAt.HasValue && beforeId.HasValue)
            query = query.Where(x => x.CreatedAt < beforeCreatedAt.Value || (x.CreatedAt == beforeCreatedAt.Value && x.Id.CompareTo(beforeId.Value) < 0));
        timing.Start("Database.MessagePageQuery");
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(limit + 1).ToListAsync(ct);
        timing.Stop();
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        timing.Start("Database.MessageMapping");
        var mapped = await MapManyAsync(rows, userId, ct);
        timing.Stop();
        var cursor = hasMore && rows.Count > 0 ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"{rows[^1].CreatedAt:O}|{rows[^1].Id}")) : null;
        timing.Complete();
        return new(mapped, cursor);
    }

    public async Task<RoomMessageItem> GetAsync(Guid userId, Guid roomId, Guid messageId, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Message", messageId);
        var message = await VisibleMessages().SingleOrDefaultAsync(x => x.RoomId == roomId && x.Id == messageId, ct)
            ?? throw new NotFoundException("Message", messageId);
        return await MapAsync(message, userId, ct);
    }

    public async Task<RoomMessageItem> EditAsync(Guid userId, Guid messageId, UpdateRoomMessageRequest request, CancellationToken ct)
    {
        var content = request.Content?.Trim();
        if (string.IsNullOrEmpty(content) || content.Length > 5000) throw new ValidationException(new Dictionary<string, string[]> { ["content"] = ["Message content must contain 1 to 5000 characters."] });
        var initial = await VisibleMessages().AsNoTracking().SingleOrDefaultAsync(x => x.Id == messageId, ct)
            ?? throw new NotFoundException("Message", messageId);
        if (initial.IsAiBot) throw new ForbiddenException("AI messages cannot be edited.");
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
        var recipients = await RecipientsAsync(message.RoomId, ct);
        await realtime.EnqueueDurableAsync(Delivery("MessageUpdated", message.RoomId, message.Id, userId, content, recipients), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await MapAsync(message, userId, ct);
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
        if (initial.IsAiBot) throw new ForbiddenException("AI messages cannot be deleted.");
        var initialAccess = await auth.GetRoomAccessAsync(initial.RoomId, userId, ct);
        if (!initialAccess.CanView) throw new NotFoundException("Message", messageId);
        if (!CommunityPermissionRules.CanDeleteMessage(initialAccess.Permissions, initial.SenderId == userId)) throw new ForbiddenException("You cannot delete this message.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var communityId = await GetMessageCommunityIdAsync(messageId, ct);
        await CommunityTransactionLock.AcquireAsync(db, communityId, ct);
        var message = await LoadVisibleMessageAfterLockAsync(messageId, ct);
        var access = await auth.GetRoomAccessAsync(message.RoomId, userId, ct);
        if (!access.CanView) throw new NotFoundException("Message", messageId);
        if (!CommunityPermissionRules.CanDeleteMessage(access.Permissions, message.SenderId == userId)) throw new ForbiddenException("You cannot delete this message.");
        message.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var recipients = await RecipientsAsync(message.RoomId, ct);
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
        using var timing = new OperationTiming(logger, "Message.Reaction", null);
        timing.SetMessageId(messageId);
        timing.Start("Database.MessageLookup");
        var message = await VisibleMessages().AsNoTracking()
            .Where(x => x.Id == messageId)
            .Select(x => new ReactionMessageSnapshot(x.RoomId, x.SenderId))
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Message", messageId);
        timing.Stop();
        timing.SetRoomId(message.RoomId);
        timing.Start("Authorization.Initial");
        if (!await auth.CanViewRoomAsync(message.RoomId, userId, ct))
            throw new NotFoundException("Message", messageId);
        if (message.SenderId != userId && await IsBlockedPairAsync(userId, message.SenderId, ct)) throw new ForbiddenException("Direct interactions with this member are unavailable.");
        timing.Stop();

        timing.Start("Validation");
        if (!string.IsNullOrWhiteSpace(type))
        {
            type = type.Trim().ToUpperInvariant();
            if (type.Length > 20 || type.Any(c => !char.IsLetterOrDigit(c) && c != '_')) throw new ValidationException(new Dictionary<string, string[]> { ["type"] = ["Reaction type is invalid."] });
        }
        timing.Stop();

        timing.Start("Database.TransactionBegin");
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        timing.Stop();

        Guid communityId;
        bool isPublic;
        if (tx is not null)
        {
            timing.Start("Database.RoomCommunityLock");
            var roomLock = await CommunityTransactionLock.AcquireForRoomAsync(db, message.RoomId, ct)
                ?? throw new NotFoundException("Room", message.RoomId);
            communityId = roomLock.CommunityId;
            isPublic = roomLock.IsPublic;
            timing.Stop();
        }
        else
        {
            timing.Start("Database.RoomCommunityLookup");
            var room = await db.Rooms.AsNoTracking().Where(x => x.Id == message.RoomId)
                .Select(x => new { x.CommunityId, x.IsPublic })
                .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Room", message.RoomId);
            communityId = room.CommunityId;
            isPublic = room.IsPublic;
            timing.Stop();
        }

        timing.Start("Database.MessageRevalidation");
        message = await VisibleMessages().AsNoTracking()
            .Where(x => x.Id == messageId)
            .Select(x => new ReactionMessageSnapshot(x.RoomId, x.SenderId))
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Message", messageId);
        timing.Stop();

        timing.Start("Authorization.Revalidate");
        if (!await auth.CanViewRoomAsync(message.RoomId, userId, ct))
            throw new NotFoundException("Message", messageId);
        if (message.SenderId != userId && await IsBlockedPairAsync(userId, message.SenderId, ct)) throw new ForbiddenException("Direct interactions with this member are unavailable.");
        timing.Stop();

        timing.Start("Database.ReactionWrite");
        int affected;
        if (db.Database.IsRelational())
        {
            if (string.IsNullOrWhiteSpace(type))
                affected = await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"RoomMessageReactions\" WHERE \"MessageId\" = {messageId} AND \"UserId\" = {userId}", ct);
            else
                affected = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "RoomMessageReactions" ("MessageId", "UserId", "Type", "CreatedAt", "QuarantinedAt")
                VALUES ({messageId}, {userId}, {type}, {DateTime.UtcNow}, NULL)
                ON CONFLICT ("MessageId", "UserId") DO UPDATE SET
                    "Type" = EXCLUDED."Type", "QuarantinedAt" = NULL
                WHERE "RoomMessageReactions"."Type" IS DISTINCT FROM EXCLUDED."Type"
                   OR "RoomMessageReactions"."QuarantinedAt" IS NOT NULL
                """, ct);
        }
        else
        {
            var existing = await db.RoomMessageReactions.SingleOrDefaultAsync(
                x => x.MessageId == messageId && x.UserId == userId, ct);
            if (string.IsNullOrWhiteSpace(type))
            {
                affected = existing is null ? 0 : 1;
                if (existing is not null) db.RoomMessageReactions.Remove(existing);
            }
            else if (existing is null)
            {
                db.RoomMessageReactions.Add(new RoomMessageReaction
                {
                    MessageId = messageId,
                    UserId = userId,
                    Type = type,
                    CreatedAt = DateTime.UtcNow
                });
                affected = 1;
            }
            else
            {
                affected = existing.Type == type && existing.QuarantinedAt is null ? 0 : 1;
                existing.Type = type;
                existing.QuarantinedAt = null;
            }
        }
        timing.Stop();
        if (affected == 0)
        {
            timing.Start("Database.Commit");
            if (tx is not null) await tx.CommitAsync(ct);
            timing.Stop();
            timing.Complete();
            return;
        }

        timing.Start("Database.RecipientLookup");
        var recipients = await RecipientsAsync(message.RoomId, communityId, isPublic, ct);
        timing.Stop();

        timing.Start("Realtime.OutboxEnqueue");
        var reactionCounts = await GetReactionCountsAsync(messageId, ct);
        var reactionRevision = db.Database.IsRelational()
            ? await db.Database.SqlQuery<long>($"SELECT txid_current() AS \"Value\"").SingleAsync(ct)
            : DateTime.UtcNow.Ticks;
        await realtime.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(), "ReactionUpdated", 1, DateTime.UtcNow, null, "ROOM", message.RoomId.ToString(),
            new Dictionary<string, object?>
            {
                ["messageId"] = messageId,
                ["userId"] = userId,
                ["type"] = type,
                ["reactions"] = reactionCounts,
                ["revision"] = reactionRevision.ToString(CultureInfo.InvariantCulture)
            }), recipients, true), ct);
        timing.Stop();

        timing.Start("Database.SaveOutbox");
        using var sqlCapture = RoomMessageDbCommandInterceptor.BeginCapture();
        var saveChangesTimer = Stopwatch.StartNew();
        await db.SaveChangesAsync(ct);
        saveChangesTimer.Stop();
        var saveCommands = sqlCapture.Snapshot();
        logger?.LogInformation(
            "Room messaging SaveChanges timing: {Operation} {SaveChangesDurationMs} ms, SQL commands {DbCommandCount} ({DbCommandDurationMs} ms)",
            "Message.Reaction", saveChangesTimer.Elapsed.TotalMilliseconds, saveCommands.CommandCount, saveCommands.CommandDurationMs);
        timing.Stop();

        timing.Start("Database.Commit");
        if (tx is not null) await tx.CommitAsync(ct);
        timing.Stop();
        timing.Complete();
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
        var recipients = await RecipientsAsync(message.RoomId, ct);
        await realtime.EnqueueDurableAsync(Delivery(pinned ? "MessagePinned" : "MessageUnpinned", message.RoomId, messageId, userId, null, recipients), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<RoomMessageItem>> GetPinsAsync(Guid userId, Guid roomId, CancellationToken ct)
    {
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        var rows = await VisibleMessages().Where(x => x.RoomId == roomId && db.RoomMessagePins.Any(p => p.MessageId == x.Id && p.RoomId == roomId && p.RemovedAt == null && p.QuarantinedAt == null))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(ct);
        return await MapManyAsync(rows, userId, ct);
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
            var recipients = await RecipientsAsync(roomId, ct);
            await realtime.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(), "RoomReadStateUpdated", 1, now, null, "ROOM", roomId.ToString(),
                new Dictionary<string, object?> { ["userId"] = userId, ["messageId"] = msg.Id, ["readAt"] = now }), recipients, true), ct);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<int> UnreadCountAsync(Guid userId, Guid roomId, CancellationToken ct)
    {
        using var timing = new OperationTiming(logger, "Message.UnreadCount", roomId);
        timing.Start("Authorization.Initial");
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        timing.Stop();
        timing.Start("Database.TransactionBegin");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        timing.Stop();
        timing.Start("Database.RoomCommunityLookup");
        var communityId = await db.Rooms.AsNoTracking().Where(x => x.Id == roomId)
            .Select(x => (Guid?)x.CommunityId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Room", roomId);
        timing.Stop();
        timing.Start("Lock.Wait");
        await CommunityTransactionLock.AcquireReadAsync(db, communityId, ct);
        timing.Stop();
        timing.Start("Authorization.Revalidate");
        if (!(await auth.GetRoomAccessAsync(roomId, userId, ct)).CanView) throw new NotFoundException("Room", roomId);
        timing.Stop();
        timing.Start("Database.ReadStateQuery");
        var state = await db.RoomReadStates.AsNoTracking().SingleOrDefaultAsync(x => x.RoomId == roomId && x.UserId == userId, ct);
        timing.Stop();
        var query = VisibleMessages().Where(x => x.RoomId == roomId && x.SenderId != userId);
        if (state?.LastReadCreatedAt is DateTime time)
        {
            // PostgreSQL orders UUIDs with its native UUID operators. Keep this tie-break
            // consistent with the message ordering and the tuple comparison in MarkReadAsync.
            query = state.LastReadMessageId is Guid lastReadMessageId
                ? query.Where(x => x.CreatedAt > time || (x.CreatedAt == time && x.Id > lastReadMessageId))
                : query.Where(x => x.CreatedAt >= time);
        }
        timing.Start("Database.UnreadCountQuery");
        var count = await query.CountAsync(ct);
        timing.Stop();
        timing.Start("Database.TransactionCommit");
        await tx.CommitAsync(ct);
        timing.Stop();
        timing.Complete();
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
        var page = await MapManyAsync(items, userId, ct);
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
    private async Task<IReadOnlyCollection<Guid>> RecipientsAsync(Guid roomId, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().Where(x => x.Id == roomId)
            .Select(x => new { x.CommunityId, x.IsPublic })
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Room", roomId);
        return await RecipientsAsync(roomId, room.CommunityId, room.IsPublic, ct);
    }

    private async Task<IReadOnlyCollection<Guid>> RecipientsAsync(
        Guid roomId,
        Guid communityId,
        bool? isPublic,
        CancellationToken ct)
    {
        if (isPublic is null)
        {
            isPublic = await db.Rooms.AsNoTracking().Where(x => x.Id == roomId)
                .Select(x => (bool?)x.IsPublic).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Room", roomId);
        }

        var members = db.CommunityMembers.Where(x => x.CommunityId == communityId && x.Status == CommunityMemberStatus.Active
            && !db.CommunityBans.Any(b => b.CommunityId == communityId && b.UserId == x.UserId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));
        if (!isPublic.Value) members = members.Where(x => db.RoomMembers.Any(m => m.RoomId == roomId && m.UserId == x.UserId)
            || db.Communities.Any(c => c.Id == communityId && c.OwnerId == x.UserId));
        var unbannedOwner = db.Communities.Where(x => x.Id == communityId && x.OwnerId != Guid.Empty
            && !db.CommunityBans.Any(b => b.CommunityId == communityId && b.UserId == x.OwnerId && b.RevokedAt == null
                && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)))
            .Select(x => x.OwnerId);
        return await members.Select(x => x.UserId).Union(unbannedOwner).ToArrayAsync(ct);
    }
    private static RealtimeDelivery Delivery(string type, Guid roomId, Guid id, Guid actor, string? content, IReadOnlyCollection<Guid> recipients) => new(
        new RealtimeEvent(Guid.NewGuid(), type, 1, DateTime.UtcNow, null, "ROOM", roomId.ToString(), new Dictionary<string, object?> { ["id"] = id, ["actorId"] = actor, ["content"] = content }), recipients, true);
    private static RealtimeDelivery MessageCreatedDelivery(RoomMessage message, string? replyToContent, string senderName,
        string? replyToSenderName, bool replyToHasAttachments, IReadOnlyCollection<Guid> recipients) => new(
        new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, message.CreatedAt, null, "ROOM", message.RoomId.ToString(),
            new Dictionary<string, object?>
            {
                ["id"] = message.Id,
                ["actorId"] = message.SenderId,
                ["senderName"] = senderName,
                ["isAiBot"] = message.IsAiBot,
                ["content"] = message.Content,
                ["replyToMessageId"] = message.ReplyToMessageId,
                ["replyToContent"] = replyToContent,
                ["replyToSenderName"] = replyToSenderName,
                ["replyToHasAttachments"] = replyToHasAttachments,
                ["createdAt"] = message.CreatedAt,
                ["updatedAt"] = message.UpdatedAt,
                ["reactions"] = new Dictionary<string, int>(),
                ["attachmentIds"] = message.Attachments.Select(attachment => attachment.Id).ToArray(),
            }), recipients, true);
    private async Task<RoomMessageItem> MapAsync(RoomMessage message, Guid userId, CancellationToken ct)
    {
        return (await MapManyAsync([message], userId, ct))[0];
    }
    private async Task<IReadOnlyList<RoomMessageItem>> MapManyAsync(IReadOnlyCollection<RoomMessage> messages, Guid userId, CancellationToken ct)
    {
        if (messages.Count == 0) return [];
        var ids = messages.Select(x => x.Id).ToArray();
        var reactionRows = await db.RoomMessageReactions.AsNoTracking().Where(x => ids.Contains(x.MessageId) && x.QuarantinedAt == null)
            .GroupBy(x => new { x.MessageId, x.Type })
            .Select(g => new { g.Key.MessageId, g.Key.Type, Count = g.Count(), ViewerCount = g.Count(x => x.UserId == userId) })
            .ToListAsync(ct);
        var replyIds = messages.Where(x => x.ReplyToMessageId.HasValue).Select(x => x.ReplyToMessageId!.Value).Distinct().ToArray();
        var replyContents = replyIds.Length == 0
            ? new Dictionary<Guid, (string? Content, Guid SenderId, bool HasAttachments)>()
            : await VisibleMessages().Where(x => replyIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Content, x.SenderId, HasAttachments = x.Attachments.Any(a => a.StorageKey != null) })
                .ToDictionaryAsync(x => x.Id, x => (x.Content, x.SenderId, x.HasAttachments), ct);
        var senderIds = messages.Select(x => x.SenderId)
            .Concat(replyContents.Values.Select(x => x.SenderId))
            .Distinct()
            .ToArray();
        var senderNames = await db.Users.AsNoTracking().Where(x => senderIds.Contains(x.Id))
            .Select(x => new { x.Id, Name = x.Profile != null && x.Profile.DisplayName != null && x.Profile.DisplayName.Trim() != "" ? x.Profile.DisplayName : x.Username })
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var attachmentRows = await db.RoomMessageAttachments.AsNoTracking().Where(x => ids.Contains(x.RoomMessageId) && x.StorageKey != null)
            .Select(x => new { x.RoomMessageId, x.Id }).ToListAsync(ct);
        return messages.Select(message =>
        {
            var messageReactions = reactionRows.Where(x => x.MessageId == message.Id).ToArray();
            return new RoomMessageItem(message.Id, message.RoomId, message.SenderId, message.Content, message.ReplyToMessageId,
                message.CreatedAt, message.UpdatedAt,
                messageReactions.ToDictionary(x => x.Type, x => x.Count),
                attachmentRows.Where(x => x.RoomMessageId == message.Id).Select(x => x.Id).ToArray(),
                messageReactions.SingleOrDefault(x => x.ViewerCount > 0)?.Type,
                message.ReplyToMessageId is Guid replyId ? replyContents.GetValueOrDefault(replyId).Content : null,
                message.IsAiBot ? "AI Thư ký" : senderNames.GetValueOrDefault(message.SenderId),
                message.ReplyToMessageId is Guid replySenderId
                    ? senderNames.GetValueOrDefault(replyContents.GetValueOrDefault(replySenderId).SenderId)
                    : null,
                message.ReplyToMessageId is Guid attachmentReplyId
                    && replyContents.GetValueOrDefault(attachmentReplyId).HasAttachments,
                message.IsAiBot);
        }).ToArray();
    }
    private async Task<string> GetUserNameAsync(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => x.Profile != null && x.Profile.DisplayName != null && x.Profile.DisplayName.Trim() != ""
                ? x.Profile.DisplayName.Trim()
                : x.Username)
            .SingleOrDefaultAsync(ct) ?? string.Empty;
    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private Task<bool> IsBlockedPairAsync(Guid first, Guid second, CancellationToken ct) =>
        db.UserBlocks.AnyAsync(x => (x.BlockerId == first && x.BlockedId == second) || (x.BlockerId == second && x.BlockedId == first), ct);

    private async Task<Dictionary<string, int>> GetReactionCountsAsync(Guid messageId, CancellationToken ct)
    {
        var counts = await db.RoomMessageReactions.AsNoTracking()
            .Where(x => x.MessageId == messageId && x.QuarantinedAt == null)
            .GroupBy(x => x.Type)
            .Select(group => new { Type = group.Key, Count = group.Count() })
            .ToDictionaryAsync(x => x.Type, x => x.Count, ct);

        if (!db.Database.IsRelational())
        {
            foreach (var entry in db.ChangeTracker.Entries<RoomMessageReaction>()
                .Where(x => x.Entity.MessageId == messageId && x.State != EntityState.Unchanged))
            {
                if (entry.State is EntityState.Modified or EntityState.Deleted)
                {
                    var previousType = entry.Property(x => x.Type).OriginalValue;
                    var previousQuarantinedAt = entry.Property(x => x.QuarantinedAt).OriginalValue;
                    if (previousQuarantinedAt is null) AdjustReactionCount(counts, previousType, -1);
                }
                if ((entry.State is EntityState.Added or EntityState.Modified)
                    && entry.Entity.QuarantinedAt is null)
                    AdjustReactionCount(counts, entry.Entity.Type, 1);
            }
        }

        return counts;
    }

    private static void AdjustReactionCount(Dictionary<string, int> counts, string type, int adjustment)
    {
        var count = counts.GetValueOrDefault(type) + adjustment;
        if (count > 0) counts[type] = count;
        else counts.Remove(type);
    }

    private sealed record ReactionMessageSnapshot(Guid RoomId, Guid SenderId);

    private sealed class OperationTiming(ILogger<RoomMessageService>? logger, string operation, Guid? roomId) : IDisposable
    {
        private readonly Stopwatch total = Stopwatch.StartNew();
        private Stopwatch? stageTimer;
        private string? stage;
        private Guid? currentRoomId = roomId;
        private Guid? messageId;
        private bool completed;

        public void SetRoomId(Guid value) => currentRoomId = value;
        public void SetMessageId(Guid value) => messageId = value;
        public void Complete() => completed = true;

        public void Start(string name)
        {
            Stop();
            stage = name;
            stageTimer = Stopwatch.StartNew();
        }

        public void Stop()
        {
            if (stageTimer is null || stage is null) return;
            stageTimer.Stop();
            logger?.LogInformation(
                "Room messaging timing: {Operation} {Stage} {DurationMs} ms (room {RoomId}, message {MessageId})",
                operation, stage, stageTimer.Elapsed.TotalMilliseconds, currentRoomId, messageId);
            stageTimer = null;
            stage = null;
        }

        public void Dispose()
        {
            Stop();
            total.Stop();
            logger?.LogInformation(
                "Room messaging total timing: {Operation} {TotalDurationMs} ms, outcome {Outcome} (room {RoomId}, message {MessageId})",
                operation, total.Elapsed.TotalMilliseconds, completed ? "succeeded" : "failed_or_cancelled", currentRoomId, messageId);
        }
    }
}
