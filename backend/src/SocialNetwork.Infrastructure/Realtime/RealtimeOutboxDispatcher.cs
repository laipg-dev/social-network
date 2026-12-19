using System.Text.Json;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Realtime;

public sealed class RealtimeOutboxDispatcher(IServiceScopeFactory scopeFactory, ILogger<RealtimeOutboxDispatcher> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchBatchAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                logger.LogError(ex, "Realtime Outbox dispatch loop failed");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task DispatchBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var coordinator = scope.ServiceProvider.GetRequiredService<IRealtimeCoordinator>();
        var subscriptionAuthorization = scope.ServiceProvider.GetRequiredService<IRealtimeSubscriptionAuthorization>();
        var now = DateTime.UtcNow;
        // Claim rows under PostgreSQL row locks. The lease is committed before network I/O,
        // so another worker cannot select them; a crashed worker's lease eventually expires.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rows = await db.RealtimeOutboxMessages.FromSqlInterpolated($"SELECT * FROM \"RealtimeOutboxMessages\" WHERE \"DispatchedAtUtc\" IS NULL AND (\"NextAttemptAtUtc\" IS NULL OR \"NextAttemptAtUtc\" <= {now}) AND (\"ProcessingUntilUtc\" IS NULL OR \"ProcessingUntilUtc\" <= {now}) ORDER BY \"CreatedAtUtc\" LIMIT 50 FOR UPDATE SKIP LOCKED").ToListAsync(cancellationToken);
        foreach (var row in rows) row.ProcessingUntilUtc = now.AddMinutes(2);
        if (rows.Count > 0) await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var events = new Dictionary<Guid, RealtimeEvent>();
        var snapshots = new Dictionary<Guid, Guid[]>();
        foreach (var row in rows)
        {
            try
            {
                var evt = JsonSerializer.Deserialize<RealtimeEvent>(row.PayloadJson, JsonOptions);
                if (evt is null) continue;
                events[row.Id] = evt;
                snapshots[row.Id] = JsonSerializer.Deserialize<Guid[]>(row.RecipientUserIdsJson, JsonOptions) ?? [];
            }
            catch (JsonException) { /* The normal per-row handler below records malformed outbox data for retry. */ }
        }
        var conversationRecipients = await ConversationOutboxRecipientFilter.FilterAsync(
            db, events.Values.ToArray(), snapshots, cancellationToken);
        foreach (var row in rows)
        {
            var dispatchTimer = Stopwatch.StartNew();
            double? coordinatorDurationMs = null;
            var outcome = "failed";
            RealtimeEvent? evt = null;
            var recipientCount = 0;
            var connectionCount = 0;
            IReadOnlyCollection<Guid> selectedRecipientUserIds = [];
            try
            {
                evt = events.TryGetValue(row.Id, out var parsedEvent)
                    ? parsedEvent
                    : JsonSerializer.Deserialize<RealtimeEvent>(row.PayloadJson, JsonOptions)!;
                var recipients = snapshots.TryGetValue(row.Id, out var parsedRecipients)
                    ? parsedRecipients
                    : JsonSerializer.Deserialize<Guid[]>(row.RecipientUserIdsJson, JsonOptions) ?? [];
                if (string.Equals(evt.ScopeType, "DIRECT_CONVERSATION", StringComparison.OrdinalIgnoreCase))
                    recipients = conversationRecipients.TryGetValue(evt.EventId, out var currentRecipients) ? currentRecipients : [];
                if (string.Equals(evt.ScopeType, "ROOM", StringComparison.OrdinalIgnoreCase)
                    && Guid.TryParse(evt.ScopeId, out var roomId))
                {
                    recipients = recipients.Intersect(await subscriptionAuthorization.ResolveRecipientsAsync("ROOM", roomId, cancellationToken)).ToArray();
                    var actorIdValue = PayloadGuid(evt, "actorId")
                        ?? (evt.EventType == "ReactionUpdated" ? PayloadGuid(evt, "userId") : null);
                    if (recipients.Length > 0 && Guid.TryParse(actorIdValue, out var actorId))
                    {
                        var blockedRecipients = await db.UserBlocks.AsNoTracking()
                            .Where(x => x.BlockerId == actorId && recipients.Contains(x.BlockedId)
                                || x.BlockedId == actorId && recipients.Contains(x.BlockerId))
                            .Select(x => x.BlockerId == actorId ? x.BlockedId : x.BlockerId)
                            .Distinct().ToArrayAsync(cancellationToken);
                        recipients = recipients.Except(blockedRecipients).ToArray();
                    }
                }
                recipientCount = recipients.Length;
                selectedRecipientUserIds = recipients;
                if (evt.ScopeType == "ROOM" && evt.EventType is "MessageCreated" or "ReactionUpdated")
                    logger.LogInformation(
                        "Realtime Outbox recipients after filtering: EventId {EventId}, EventType {EventType}, RecipientUserIds {RecipientUserIds}",
                        evt.EventId, evt.EventType, selectedRecipientUserIds);

                if (!await IsG2DeliveryStillValidAsync(db, evt, cancellationToken))
                {
                    // A message may be quarantined or a notification suppressed after its
                    // outbox row was committed. Do not replay stale protected content.
                    row.DispatchedAtUtc = DateTime.UtcNow;
                    row.ProcessingUntilUtc = null;
                    row.LastError = null;
                    outcome = "filtered";
                    continue;
                }
                if (recipients.Length == 0)
                {
                    row.DispatchedAtUtc = DateTime.UtcNow;
                    row.ProcessingUntilUtc = null;
                    row.LastError = null;
                    outcome = "no_recipients";
                    continue;
                }
                var coordinatorTimer = Stopwatch.StartNew();
                var deliveryResult = await coordinator.DeliverAsync(
                    new RealtimeDelivery(evt, recipients, true), cancellationToken);
                coordinatorTimer.Stop();
                coordinatorDurationMs = coordinatorTimer.Elapsed.TotalMilliseconds;
                recipientCount = deliveryResult.RecipientCount;
                connectionCount = deliveryResult.ConnectionCount;
                row.DispatchedAtUtc = DateTime.UtcNow;
                row.LastError = null;
                row.ProcessingUntilUtc = null;
                outcome = recipientCount == 0
                    ? "no_recipients"
                    : connectionCount == 0 ? "no_connections" : "sent";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcome = "failed";
                row.Attempts++;
                row.LastError = ex.Message.Length > 1900 ? ex.Message[..1900] : ex.Message;
                row.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, Math.Min(row.Attempts, 8))));
                row.ProcessingUntilUtc = null;
                logger.LogWarning(ex, "Realtime Outbox event {EventId} dispatch failed on attempt {Attempt}", row.Id, row.Attempts);
            }
            finally
            {
                dispatchTimer.Stop();
                if (evt is not null
                    && evt.ScopeType == "ROOM"
                    && evt.EventType is "MessageCreated" or "ReactionUpdated"
                    && Guid.TryParse(evt.ScopeId, out var roomId))
                {
                    var messageId = Guid.TryParse(PayloadGuid(evt, evt.EventType == "ReactionUpdated" ? "messageId" : "id"), out var parsedMessageId)
                        ? parsedMessageId
                        : (Guid?)null;
                    logger.LogInformation(
                        "Room realtime dispatch: EventId {EventId}, EventType {EventType}, {Operation}, dispatch {DispatchDurationMs} ms, coordinator {CoordinatorDurationMs} ms, outcome {Outcome}, recipients {RecipientCount}, connections {ConnectionCount}, recipient user IDs {RecipientUserIds} (room {RoomId}, message {MessageId})",
                        evt.EventId, evt.EventType,
                        evt.EventType == "MessageCreated" ? "Message.Create" : "Message.Reaction",
                        dispatchTimer.Elapsed.TotalMilliseconds, coordinatorDurationMs, outcome, recipientCount,
                        connectionCount, selectedRecipientUserIds, roomId, messageId);
                }
            }
        }
        if (rows.Count > 0) await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<bool> IsG2DeliveryStillValidAsync(AppDbContext db, RealtimeEvent evt, CancellationToken ct)
    {
        if (evt.EventType == "MessageDeleted") return true;
        if (evt.EventType is "MessageCreated" or "MessageUpdated" or "ReactionUpdated" or "MessagePinned" or "MessageUnpinned" or "RoomReadStateUpdated")
        {
            if (!Guid.TryParse(PayloadGuid(evt, evt.EventType is "ReactionUpdated" or "RoomReadStateUpdated" ? "messageId" : "id"), out var messageId)) return false;
            return await db.RoomMessages.AnyAsync(x => x.Id == messageId && x.DeletedAt == null && x.QuarantinedAt == null
                && !db.CommunityBans.Any(b => b.CommunityId == x.Room.CommunityId && b.UserId == x.SenderId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)), ct);
        }
        if (evt.EventType == "NotificationCreated")
        {
            if (!Guid.TryParse(PayloadGuid(evt, "notificationId"), out var notificationId)) return false;
            var notification = await db.Notifications.AsNoTracking().Where(x => x.Id == notificationId && x.SuppressedAt == null)
                .Select(x => new { x.UserId, x.ActorId, x.ReferenceId, x.ReferenceType, x.Type }).SingleOrDefaultAsync(ct);
            if (notification is null) return false;
            if (!string.Equals(evt.ScopeType, "USER", StringComparison.OrdinalIgnoreCase)
                || !Guid.TryParse(evt.ScopeId, out var notificationRecipient) || notificationRecipient != notification.UserId) return false;
            if (notification.ActorId is Guid actor && await db.UserBlocks.AnyAsync(b => (b.BlockerId == notification.UserId && b.BlockedId == actor)
                || (b.BlockerId == actor && b.BlockedId == notification.UserId), ct)) return false;
            if (notification.ReferenceType == "POST" && (notification.ReferenceId is not Guid postId
                || !await db.Posts.AnyAsync(x => x.Id == postId && x.Status == "ACTIVE" && x.QuarantinedAt == null, ct))) return false;
            if (notification.ReferenceType == "COMMENT" && (notification.ReferenceId is not Guid commentId
                || !await db.Comments.AnyAsync(x => x.Id == commentId && x.Status == "ACTIVE" && x.QuarantinedAt == null && x.Post.Status == "ACTIVE" && x.Post.QuarantinedAt == null, ct))) return false;
            if (notification.ReferenceType == "FRIEND_REQUEST" && (notification.ReferenceId is not Guid requestId
                || !await db.FriendRequests.AnyAsync(x => x.Id == requestId && (notification.Type == "FRIEND_REQUEST_RECEIVED"
                    ? x.Status == "PENDING" || x.Status == "ACCEPTED" : x.Status == "ACCEPTED" || x.Status == "REMOVED"), ct))) return false;
            return notification.ReferenceType != "ROOM_MESSAGE" || notification.ReferenceId is Guid messageId
                && await db.RoomMessages.AnyAsync(x => x.Id == messageId && x.DeletedAt == null && x.QuarantinedAt == null
                    && !db.CommunityBans.Any(b => b.CommunityId == x.Room.CommunityId && b.UserId == x.SenderId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)), ct);
        }
        return true;
    }

    private static string? PayloadGuid(RealtimeEvent evt, string key) => evt.Payload.TryGetValue(key, out var value)
        ? value switch { Guid guid => guid.ToString(), JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString(), string text => text, _ => null }
        : null;
}
