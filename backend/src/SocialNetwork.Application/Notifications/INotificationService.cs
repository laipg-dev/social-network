namespace SocialNetwork.Application.Notifications;

public sealed record NotificationItem(Guid Id, Guid? ActorId, string Type, string? Title, string? Content,
    Guid? ReferenceId, string? ReferenceType, bool IsRead, DateTime CreatedAtUtc, DateTime? ReadAtUtc);
public sealed record NotificationPage(IReadOnlyList<NotificationItem> Items, int Page, int PageSize, int TotalCount, int UnreadCount);

public interface INotificationService
{
    Task QueueAsync(Guid recipientId, Guid? actorId, string type, string? title, string? content,
        string? referenceType, Guid? referenceId, string deduplicationKey, CancellationToken cancellationToken = default);
    Task<NotificationPage> GetPageAsync(Guid userId, int page, int pageSize, bool? unreadOnly, CancellationToken cancellationToken = default);
    Task<NotificationItem?> GetAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default);
    Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default);
    Task<int> MarkAllReadAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default);
}
