using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Messaging;

public sealed class RoomMessagePinConfiguration : IEntityTypeConfiguration<RoomMessagePin>
{
    public void Configure(EntityTypeBuilder<RoomMessagePin> b)
    {
        b.HasKey(x => new { x.RoomId, x.MessageId });
        b.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Message).WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.PinnedBy).WithMany().HasForeignKey(x => x.PinnedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RoomId, x.RemovedAt, x.QuarantinedAt });
    }
}
