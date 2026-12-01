using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Communities.Entities;

namespace SocialNetwork.Domain.Messaging.Entities;

public class RoomMessagePin
{
    public Guid RoomId { get; set; }
    public Guid MessageId { get; set; }
    public Guid PinnedById { get; set; }
    public DateTime PinnedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RemovedAt { get; set; }
    public DateTime? QuarantinedAt { get; set; }
    public Room Room { get; set; } = null!;
    public RoomMessage Message { get; set; } = null!;
    public User PinnedBy { get; set; } = null!;
}
