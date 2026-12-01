namespace SocialNetwork.Application.Common.Realtime;

public sealed record UserPresence(Guid UserId, bool IsOnline, DateTime? LastSeenAtUtc);

public interface IPresenceService
{
    Task ConnectedAsync(Guid userId, string connectionId, DateTime expiresAtUtc, CancellationToken cancellationToken = default);
    Task DisconnectedAsync(Guid userId, string connectionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<string>> RevokeConnectionsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserPresence>> GetAuthorizedAsync(Guid requesterId, IEnumerable<Guid> userIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserPresence>> GetConversationAsync(Guid requesterId, Guid conversationId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserPresence>> GetFriendsAsync(Guid requesterId, CancellationToken cancellationToken = default);
}
