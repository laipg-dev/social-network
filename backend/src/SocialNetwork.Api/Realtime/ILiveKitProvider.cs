using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Api.Realtime;

public interface ILiveKitProvider
{
    Task<object> CreateOrGetParticipantAccessAsync(string roomName, Guid userId, string participantIdentity, Guid? callId, CancellationToken cancellationToken);
    Task ClosePrivateCallRoomAsync(string roomName, CancellationToken cancellationToken);
    Task<bool> MuteUserAudioAndVerifyAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool?> IsUserAudioUnmutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken cancellationToken);
    Task<bool> MuteParticipantAudioAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken cancellationToken);
    Task<bool> SetParticipantAudioMutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, bool muted, CancellationToken cancellationToken);
    Task<bool> RemoveParticipantAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken cancellationToken);
}
