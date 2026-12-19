using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Messaging.Ai;

public sealed class AiSecretaryWorker(
    AiSecretaryQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<AiSecretaryWorker> logger) : BackgroundService
{
    private readonly Dictionary<string, (DateTimeOffset Window, int Count)> _rates = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var request in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try { await ProcessAsync(request, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "AI secretary request failed for room {RoomId}", request.RoomId);
            }
        }
    }

    private async Task ProcessAsync(AiSecretaryRequest request, CancellationToken ct)
    {
        logger.LogInformation("AI secretary job received: RoomId {RoomId}, UserId {UserId}", request.RoomId, request.UserId);
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var auth = scope.ServiceProvider.GetRequiredService<ICommunityAuthorization>();
        var realtime = scope.ServiceProvider.GetRequiredService<IRealtimeEventPublisher>();
        var ai = scope.ServiceProvider.GetRequiredService<IAiSecretaryService>();

        var access = await auth.GetRoomAccessAsync(request.RoomId, request.UserId, ct);
        if (!access.CanView)
            return;

        var room = await db.Rooms.AsNoTracking()
            .Where(x => x.Id == request.RoomId
                && x.Status == RoomStatus.Active
                && x.Community.Status == CommunityStatus.Active)
            .Select(x => new { x.IsAiEnabled, x.CommunityId, x.IsPublic })
            .SingleOrDefaultAsync(ct);
        if (room is null) return;
        var recipients = await RecipientsAsync(db, request.RoomId, room.CommunityId, room.IsPublic, ct);

        if (!room.IsAiEnabled)
        {
            await SaveBotMessageAsync(db, realtime, room.CommunityId, room.IsPublic, request, "Tính năng AI đang tắt trong phòng này.", ct);
            await PublishFinishedAsync(realtime, request.RoomId, request.UserId, recipients, false, ct);
            return;
        }
        if (string.IsNullOrWhiteSpace(request.Question))
        {
            await SaveBotMessageAsync(db, realtime, room.CommunityId, room.IsPublic, request, "Vui lòng nhập câu hỏi sau @AI.", ct);
            await PublishFinishedAsync(realtime, request.RoomId, request.UserId, recipients, false, ct);
            return;
        }
        if (!AllowRequest(request))
        {
            await SaveBotMessageAsync(db, realtime, room.CommunityId, room.IsPublic, request, "Bạn hoặc phòng đã yêu cầu AI quá thường xuyên. Vui lòng thử lại sau.", ct);
            await PublishFinishedAsync(realtime, request.RoomId, request.UserId, recipients, false, ct);
            return;
        }

        await PublishTypingAsync(realtime, request.RoomId, request.UserId, recipients, ct);
        try
        {
            logger.LogInformation("AI secretary Gemini request starting: RoomId {RoomId}", request.RoomId);
            var answer = await ai.GenerateAsync(request.RoomId, request.Question, ct);
            logger.LogInformation("AI secretary Gemini request completed: RoomId {RoomId}", request.RoomId);
            var accessBeforeSave = await auth.GetRoomAccessAsync(request.RoomId, request.UserId, ct);
            if (!accessBeforeSave.CanView) return;
            var stillEnabled = await db.Rooms.AsNoTracking()
                .Where(x => x.Id == request.RoomId)
                .Select(x => x.IsAiEnabled)
                .SingleOrDefaultAsync(ct);
            if (!stillEnabled) return;
            await SaveBotMessageAsync(db, realtime, room.CommunityId, room.IsPublic, request, answer, ct);
            logger.LogInformation("AI secretary message saved and queued: RoomId {RoomId}", request.RoomId);
            await PublishFinishedAsync(realtime, request.RoomId, request.UserId, recipients, false, ct);
        }
        catch (AiSecretaryException ex)
        {
            await SaveBotMessageAsync(db, realtime, room.CommunityId, room.IsPublic, request, "Xin lỗi, " + ex.Message, ct);
            await PublishFinishedAsync(realtime, request.RoomId, request.UserId, recipients, true, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            await SaveBotMessageAsync(db, realtime, room.CommunityId, room.IsPublic, request, "Xin lỗi, AI tạm thời không thể trả lời. Vui lòng thử lại sau.", ct);
            await PublishFinishedAsync(realtime, request.RoomId, request.UserId, recipients, true, ct);
        }
    }

    private bool AllowRequest(AiSecretaryRequest request)
    {
        var now = DateTimeOffset.UtcNow;
        var staleKeys = _rates.Where(x => now - x.Value.Window >= TimeSpan.FromMinutes(5)).Select(x => x.Key).ToArray();
        foreach (var staleKey in staleKeys) _rates.Remove(staleKey);
        var userKey = $"u:{request.UserId:N}";
        var roomKey = $"r:{request.RoomId:N}";
        return Increment(userKey, now, 10) && Increment(roomKey, now, 30);
    }

    private bool Increment(string key, DateTimeOffset now, int limit)
    {
        if (!_rates.TryGetValue(key, out var state) || now - state.Window >= TimeSpan.FromMinutes(1))
        {
            _rates[key] = (now, 1);
            return true;
        }
        if (state.Count >= limit) return false;
        _rates[key] = (state.Window, state.Count + 1);
        return true;
    }

    private static async Task<IReadOnlyCollection<Guid>> RecipientsAsync(AppDbContext db, Guid roomId,
        Guid communityId, bool isPublic, CancellationToken ct)
    {
        var members = db.CommunityMembers.Where(x => x.CommunityId == communityId && x.Status == CommunityMemberStatus.Active
            && !db.CommunityBans.Any(b => b.CommunityId == communityId && b.UserId == x.UserId
                && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));
        if (!isPublic)
            members = members.Where(x => db.RoomMembers.Any(m => m.RoomId == roomId && m.UserId == x.UserId)
                || db.Communities.Any(c => c.Id == communityId && c.OwnerId == x.UserId));
        var recipients = await members.Select(x => x.UserId).Distinct().ToArrayAsync(ct);
        var owner = await db.Communities.Where(x => x.Id == communityId).Select(x => (Guid?)x.OwnerId).SingleOrDefaultAsync(ct);
        if (owner is Guid communityOwnerId)
        {
            var ownerIsBanned = await db.CommunityBans.AnyAsync(b => b.CommunityId == communityId && b.UserId == communityOwnerId
                && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow), ct);
            if (!ownerIsBanned && !recipients.Contains(communityOwnerId))
                return recipients.Append(communityOwnerId).ToArray();
        }
        return recipients;
    }

    private static async Task PublishTypingAsync(IRealtimeEventPublisher realtime, Guid roomId, Guid userId,
        IReadOnlyCollection<Guid> recipients, CancellationToken ct)
    {
        await realtime.PublishTransientAsync(new RealtimeDelivery(
            new RealtimeEvent(Guid.NewGuid(), "AiTyping", 1, DateTime.UtcNow, null, "ROOM", roomId.ToString(),
                new Dictionary<string, object?> { ["roomId"] = roomId, ["requestingUserId"] = userId, ["isTyping"] = true }),
            recipients, false), ct);
    }

    private static async Task PublishFinishedAsync(IRealtimeEventPublisher realtime, Guid roomId, Guid userId,
        IReadOnlyCollection<Guid> recipients, bool error, CancellationToken ct)
    {
        await realtime.PublishTransientAsync(new RealtimeDelivery(
            new RealtimeEvent(Guid.NewGuid(), "AiFinished", 1, DateTime.UtcNow, null, "ROOM", roomId.ToString(),
                new Dictionary<string, object?> { ["roomId"] = roomId, ["requestingUserId"] = userId, ["isTyping"] = false, ["error"] = error }),
            recipients, false), ct);
    }

    private static async Task SaveBotMessageAsync(AppDbContext db, IRealtimeEventPublisher realtime,
        Guid communityId, bool isPublic, AiSecretaryRequest request, string content, CancellationToken ct)
    {
        var message = new RoomMessage
        {
            RoomId = request.RoomId,
            SenderId = request.UserId,
            Content = content.Length <= 5000 ? content : content[..5000],
            IsAiBot = true
        };
        db.RoomMessages.Add(message);

        var recipients = await RecipientsAsync(db, request.RoomId, communityId, isPublic, ct);

        await realtime.EnqueueDurableAsync(new RealtimeDelivery(
            new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, message.CreatedAt, null, "ROOM", request.RoomId.ToString(),
                new Dictionary<string, object?>
                {
                    ["id"] = message.Id,
                    ["actorId"] = message.SenderId,
                    ["senderName"] = "AI Thư ký",
                    ["isAiBot"] = true,
                    ["content"] = message.Content,
                    ["replyToMessageId"] = (Guid?)null,
                    ["replyToContent"] = (string?)null,
                    ["replyToSenderName"] = (string?)null,
                    ["replyToHasAttachments"] = false,
                    ["createdAt"] = message.CreatedAt,
                    ["updatedAt"] = (DateTime?)null,
                    ["reactions"] = new Dictionary<string, int>(),
                    ["attachmentIds"] = Array.Empty<Guid>(),
                }), recipients, true), ct);
        await db.SaveChangesAsync(ct);
    }
}
