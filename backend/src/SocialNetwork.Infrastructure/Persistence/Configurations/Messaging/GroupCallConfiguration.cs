using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Messaging;

public sealed class GroupCallConfiguration : IEntityTypeConfiguration<GroupCall>
{
    public void Configure(EntityTypeBuilder<GroupCall> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.LiveKitRoomName).HasMaxLength(100).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.ConversationId).HasFilter("\"Status\" = 'ACTIVE'").IsUnique();
        b.HasIndex(x => x.CreatedByUserId);
        b.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SocialNetwork.Domain.Identity.Entities.User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Participants).WithOne(x => x.Call).HasForeignKey(x => x.CallId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GroupCallParticipantConfiguration : IEntityTypeConfiguration<GroupCallParticipant>
{
    public void Configure(EntityTypeBuilder<GroupCallParticipant> b)
    {
        b.HasKey(x => new { x.CallId, x.UserId });
        b.HasOne(x => x.Call).WithMany(x => x.Participants).HasForeignKey(x => x.CallId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<SocialNetwork.Domain.Identity.Entities.User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.CallId, x.LeftAt });
        b.HasIndex(x => x.UserId);
    }
}
