namespace SocialNetwork.Application.Common.Realtime;

public interface IRealtimeCoordinator
{
    Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(
        RealtimeDelivery delivery,
        CancellationToken cancellationToken = default);
}
