namespace SocialNetwork.Api.Services.Calls;

public interface ICommunityVoiceModerationService
{
    Task MuteMemberAsync(
        Guid communityId,
        Guid roomId,
        Guid moderatorUserId,
        Guid targetUserId,
        CancellationToken cancellationToken);

    Task RemoveMemberAsync(
        Guid communityId,
        Guid roomId,
        Guid moderatorUserId,
        Guid targetUserId,
        CancellationToken cancellationToken);
}
