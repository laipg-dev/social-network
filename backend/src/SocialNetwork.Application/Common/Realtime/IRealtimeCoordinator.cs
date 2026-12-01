namespace SocialNetwork.Application.Common.Realtime;

public interface IRealtimeCoordinator
{
    Task DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default);
}
