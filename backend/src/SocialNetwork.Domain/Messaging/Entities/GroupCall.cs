namespace SocialNetwork.Domain.Messaging.Entities;

public sealed class GroupCall
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public string LiveKitRoomName { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
    public string Status { get; set; } = "ACTIVE";
    public ICollection<GroupCallParticipant> Participants { get; set; } = new List<GroupCallParticipant>();
}

public sealed class GroupCallParticipant
{
    public Guid CallId { get; set; }
    public Guid UserId { get; set; }
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LeftAt { get; set; }
    public GroupCall Call { get; set; } = null!;
}
