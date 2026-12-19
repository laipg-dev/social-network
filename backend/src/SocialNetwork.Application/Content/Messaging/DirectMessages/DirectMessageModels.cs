namespace SocialNetwork.Application.Content.Messaging.DirectMessages;
public sealed class GroupConversationOptions { public int MaxMembers { get; set; } = 50; }
public sealed record DirectConversationSummary(Guid Id, Guid OtherUserId, string OtherUsername, string? LastMessage, DateTime? LastMessageAt, int UnreadCount, string Type = "DIRECT", string? Name = null, int MemberCount = 2, string? OtherDisplayName = null);
public sealed record GroupMemberDto(Guid UserId, string Username, string? DisplayName, string Role, DateTime JoinedAt);
public sealed record GroupConversationDto(Guid Id, string Name, Guid OwnerId, DateTime CreatedAt, IReadOnlyList<GroupMemberDto> Members);
public sealed record CreateGroupConversationRequest(string Name, IReadOnlyList<Guid> MemberIds);
public sealed record RenameGroupConversationRequest(string Name);
public sealed record AddGroupMembersRequest(IReadOnlyList<Guid> MemberIds);
public sealed record SetGroupMemberRoleRequest(string? Role);
public sealed record DirectMessageDto(Guid Id, Guid ConversationId, Guid SenderId, string SenderUsername, string? Content, DateTime CreatedAt, DateTime? UpdatedAt, DateTime? DeletedAt, string? SenderName = null);
public sealed record DirectMessagePage(IReadOnlyList<DirectMessageDto> Items, string? NextCursor);
public sealed record SendDirectMessageRequest(string Content);
public sealed record EditDirectMessageRequest(string Content);
public interface IDirectMessageService
{
 Task<Guid> GetOrCreateConversationAsync(Guid userId, Guid otherUserId, CancellationToken ct);
 Task<IReadOnlyList<DirectConversationSummary>> ListConversationsAsync(Guid userId, CancellationToken ct);
 Task<DirectConversationSummary> GetConversationAsync(Guid userId, Guid conversationId, CancellationToken ct);
 Task<DirectMessagePage> HistoryAsync(Guid userId, Guid conversationId, DateTime? before, Guid? beforeId, int limit, CancellationToken ct);
 Task<DirectMessageDto> SendAsync(Guid userId, Guid conversationId, string content, CancellationToken ct);
 Task<DirectMessageDto> EditAsync(Guid userId, Guid messageId, string content, CancellationToken ct);
 Task DeleteAsync(Guid userId, Guid messageId, CancellationToken ct);
 Task<int> MarkReadAsync(Guid userId, Guid conversationId, CancellationToken ct);
 Task<GroupConversationDto> CreateGroupAsync(Guid userId, CreateGroupConversationRequest request, CancellationToken ct);
 Task<GroupConversationDto> GetGroupAsync(Guid userId, Guid conversationId, CancellationToken ct);
 Task<GroupConversationDto> RenameGroupAsync(Guid userId, Guid conversationId, string name, CancellationToken ct);
 Task<GroupConversationDto> AddGroupMembersAsync(Guid userId, Guid conversationId, IReadOnlyList<Guid> memberIds, CancellationToken ct);
 Task RemoveGroupMemberAsync(Guid userId, Guid conversationId, Guid memberId, CancellationToken ct);
 Task LeaveGroupAsync(Guid userId, Guid conversationId, CancellationToken ct);
 Task SetGroupMemberRoleAsync(Guid userId, Guid conversationId, Guid memberId, string? role, CancellationToken ct);
}
