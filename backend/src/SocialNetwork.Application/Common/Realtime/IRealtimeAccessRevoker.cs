namespace SocialNetwork.Application.Common.Realtime;

public interface IRealtimeAccessRevoker
{
    Task RevokeResourceAsync(string resourceType, Guid resourceId, CancellationToken cancellationToken = default);
    Task RevokeUserResourceAsync(Guid userId, string resourceType, Guid resourceId, CancellationToken cancellationToken = default);
    Task RevokeUserAsync(Guid userId, CancellationToken cancellationToken = default);
}
