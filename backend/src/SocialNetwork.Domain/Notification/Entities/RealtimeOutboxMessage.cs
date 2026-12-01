namespace SocialNetwork.Domain.Notification.Entities;

public class RealtimeOutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string EventType { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
    public string PayloadJson { get; set; } = string.Empty;
    public string RecipientUserIdsJson { get; set; } = "[]";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? DispatchedAtUtc { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? ProcessingUntilUtc { get; set; }
}
