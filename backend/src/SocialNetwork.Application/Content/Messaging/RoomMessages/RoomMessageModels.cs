namespace SocialNetwork.Application.Content.Messaging.RoomMessages;

public sealed record CreateRoomMessageRequest(string? Content, Guid? ReplyToMessageId = null);
public sealed record UpdateRoomMessageRequest(string? Content);
public sealed record SetRoomReactionRequest(string Type);
public sealed record RoomMessageImage(Stream Content, string FileName);
public sealed record RoomMessageItem(Guid Id, Guid RoomId, Guid SenderId, string? Content, Guid? ReplyToMessageId,
    DateTime CreatedAt, DateTime? UpdatedAt, IReadOnlyDictionary<string, int> Reactions, IReadOnlyList<Guid> AttachmentIds,
    string? MyReaction = null, string? ReplyToContent = null, string? SenderName = null,
    string? ReplyToSenderName = null, bool ReplyToHasAttachments = false, bool IsAiBot = false);
public sealed record RoomMessagePage(IReadOnlyList<RoomMessageItem> Items, string? NextCursor);
public sealed record RoomMessageSearchPage(IReadOnlyList<RoomMessageItem> Items, string? NextCursor);

public interface IRoomMessageService
{
    Task<RoomMessageItem> CreateAsync(Guid userId, Guid roomId, CreateRoomMessageRequest request, IReadOnlyList<RoomMessageImage>? images, CancellationToken ct);
    Task<string> GetAttachmentUrlAsync(Guid userId, Guid attachmentId, Uri requestBaseUri, CancellationToken ct);
    Task<RoomMessagePage> HistoryAsync(Guid userId, Guid roomId, DateTime? beforeCreatedAt, Guid? beforeId, int limit, CancellationToken ct);
    Task<RoomMessageItem> GetAsync(Guid userId, Guid roomId, Guid messageId, CancellationToken ct);
    Task<RoomMessageItem> EditAsync(Guid userId, Guid messageId, UpdateRoomMessageRequest request, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid messageId, CancellationToken ct);
    Task SetReactionAsync(Guid userId, Guid messageId, string? type, CancellationToken ct);
    Task PinAsync(Guid userId, Guid messageId, bool pinned, CancellationToken ct);
    Task<IReadOnlyList<RoomMessageItem>> GetPinsAsync(Guid userId, Guid roomId, CancellationToken ct);
    Task MarkReadAsync(Guid userId, Guid roomId, Guid messageId, CancellationToken ct);
    Task<int> UnreadCountAsync(Guid userId, Guid roomId, CancellationToken ct);
    Task<RoomMessageSearchPage> SearchAsync(Guid userId, Guid roomId, string query, DateTime? beforeCreatedAt, Guid? beforeId, int limit, CancellationToken ct);
    Task RestoreAsync(Guid userId, Guid messageId, CancellationToken ct);
}
