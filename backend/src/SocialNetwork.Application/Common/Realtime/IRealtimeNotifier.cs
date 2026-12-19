namespace SocialNetwork.Application.Common.Realtime;

public interface IRealtimeNotifier
{
    Task<int> SendToUserAsync(
        Guid userId,
        string eventName,
        object data,
        CancellationToken cancellationToken = default,
        Guid? eventId = null);

    Task SendToUsersAsync(
        IEnumerable<Guid> userIds,
        string eventName,
        object data,
        CancellationToken cancellationToken = default);

    Task SendToGroupAsync(
        string groupName,
        string eventName,
        object data,
        CancellationToken cancellationToken = default);

    Task<int> SendToRoomAsync(
        Guid roomId,
        IEnumerable<Guid> recipientUserIds,
        string eventName,
        object data,
        CancellationToken cancellationToken = default,
        Guid? eventId = null);
}