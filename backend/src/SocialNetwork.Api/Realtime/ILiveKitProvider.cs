using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Api.Realtime;

public interface ILiveKitProvider
{
    Task<object> CreateOrGetParticipantAccessAsync(GroupCall call, Guid userId, CancellationToken cancellationToken);
    Task<object> CreateOrGetParticipantAccessAsync(PrivateCall call, Guid userId, CancellationToken cancellationToken);
    Task ClosePrivateCallRoomAsync(string roomName, CancellationToken cancellationToken);
    Task<bool> MuteUserAudioAndVerifyAsync(Guid userId, CancellationToken cancellationToken);
    Task<object> CreateOrGetParticipantAccessAsync(string roomName, Guid userId, CancellationToken cancellationToken);
}
