namespace SocialNetwork.Domain.Messaging.Entities;

public class RoomReadState
{
    public Guid RoomId { get; set; }
    public Guid UserId { get; set; }
    public Guid? LastReadMessageId { get; set; }
    public DateTime? LastReadCreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
