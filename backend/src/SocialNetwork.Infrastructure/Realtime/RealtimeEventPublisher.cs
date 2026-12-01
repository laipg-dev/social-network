using System.Text.Json;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Domain.Notification.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Realtime;

public sealed class RealtimeEventPublisher(AppDbContext db, IRealtimeCoordinator coordinator) : IRealtimeEventPublisher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task PublishTransientAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) =>
        coordinator.DeliverAsync(delivery, cancellationToken);

    public Task EnqueueDurableAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default)
    {
        if (delivery.RecipientUserIds.Count == 0) return Task.CompletedTask;
        db.RealtimeOutboxMessages.Add(new RealtimeOutboxMessage
        {
            Id = delivery.Event.EventId,
            EventType = delivery.Event.EventType,
            Version = delivery.Event.Version,
            PayloadJson = JsonSerializer.Serialize(delivery.Event, JsonOptions),
            RecipientUserIdsJson = JsonSerializer.Serialize(delivery.RecipientUserIds.Distinct(), JsonOptions),
            CreatedAtUtc = delivery.Event.OccurredAtUtc
        });
        return Task.CompletedTask;
    }
}
