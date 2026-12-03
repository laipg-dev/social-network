namespace SocialNetwork.Domain.Messaging.Entities;

/// <summary>A persisted 1-to-1 audio call. Separate from group conversation calls.</summary>
public sealed class PrivateCall
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid CallerId { get; set; }
    public Guid CalleeId { get; set; }
    public string LiveKitRoomName { get; set; } = string.Empty;
    public string Status { get; set; } = "RINGING";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastActivityAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? ConnectedAt { get; set; }
    public DateTime? EndedAt { get; set; }
}
