namespace SocialNetwork.Application.Common.Realtime;

public interface IRealtimeEventPublisher
{
    Task PublishTransientAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default);
    Task EnqueueDurableAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default);
}
