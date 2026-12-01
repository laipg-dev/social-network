using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Messaging;

public sealed class RoomMessageReactionConfiguration : IEntityTypeConfiguration<RoomMessageReaction>
{
    public void Configure(EntityTypeBuilder<RoomMessageReaction> b)
    {
        b.HasKey(x => new { x.MessageId, x.UserId });
        b.Property(x => x.Type).HasMaxLength(20).IsRequired();
        b.HasOne(x => x.Message).WithMany(x => x.Reactions).HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.MessageId, x.QuarantinedAt });
    }
}
