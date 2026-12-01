namespace SocialNetwork.Domain.Messaging.Entities;

public class RoomMessageAttachment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // Foreign Key
    public Guid RoomMessageId { get; set; }

    // Legacy public URL retained for migration/audit compatibility. New uploads use StorageKey.
    public string? Url { get; set; }
    public string? StorageKey { get; set; }
    public string FileType { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public long? FileSize { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public RoomMessage RoomMessage { get; set; } = null!;
}
