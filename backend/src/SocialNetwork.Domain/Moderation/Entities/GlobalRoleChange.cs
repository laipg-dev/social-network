using SocialNetwork.Domain.Identity.Entities;

namespace SocialNetwork.Domain.Moderation.Entities;

public sealed class GlobalRoleChange
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorId { get; set; }
    public Guid TargetUserId { get; set; }
    public string PreviousRole { get; set; } = "USER";
    public string NewRole { get; set; } = "USER";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public User Actor { get; set; } = null!;
    public User TargetUser { get; set; } = null!;
}
