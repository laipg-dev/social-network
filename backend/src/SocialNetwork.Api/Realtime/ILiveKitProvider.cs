using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Api.Realtime;

public interface ILiveKitProvider
{
    Task<object> CreateOrGetParticipantAccessAsync(GroupCall call, Guid userId, CancellationToken cancellationToken);
}
