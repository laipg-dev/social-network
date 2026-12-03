using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Messaging;

public sealed class PrivateCallConfiguration : IEntityTypeConfiguration<PrivateCall>
{
    public void Configure(EntityTypeBuilder<PrivateCall> b)
    {
        b.ToTable(t =>
        {
            t.HasCheckConstraint("CK_PrivateCalls_DistinctParticipants", "\"CallerId\" <> \"CalleeId\"");
            t.HasCheckConstraint("CK_PrivateCalls_Status", "\"Status\" IN ('RINGING','CONNECTING','CONNECTED','REJECTED','CANCELLED','ENDED','MISSED','FAILED')");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.LiveKitRoomName).HasMaxLength(100).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.HasIndex(x => new { x.CallerId, x.CreatedAt });
        b.HasIndex(x => new { x.CalleeId, x.CreatedAt });
        b.HasIndex(x => new { x.Status, x.ExpiresAt });
        b.HasIndex(x => x.LiveKitRoomName).IsUnique();
        b.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SocialNetwork.Domain.Identity.Entities.User>().WithMany().HasForeignKey(x => x.CallerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SocialNetwork.Domain.Identity.Entities.User>().WithMany().HasForeignKey(x => x.CalleeId).OnDelete(DeleteBehavior.Restrict);
    }
}
