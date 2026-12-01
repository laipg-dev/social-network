namespace SocialNetwork.Application.Common.Realtime;

public interface IRealtimeSubscriptionAuthorization
{
    Task<bool> CanSubscribeAsync(Guid userId, string resourceType, Guid resourceId, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Guid>> ResolveRecipientsAsync(string resourceType, Guid resourceId, CancellationToken cancellationToken = default);
}
