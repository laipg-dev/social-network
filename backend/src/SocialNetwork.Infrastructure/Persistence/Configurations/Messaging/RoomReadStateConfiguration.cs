using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Messaging;

public sealed class RoomReadStateConfiguration : IEntityTypeConfiguration<RoomReadState>
{
    public void Configure(EntityTypeBuilder<RoomReadState> b)
    {
        b.HasKey(x => new { x.RoomId, x.UserId });
        b.HasOne<SocialNetwork.Domain.Communities.Entities.Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<SocialNetwork.Domain.Identity.Entities.User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<RoomMessage>().WithMany().HasForeignKey(x => x.LastReadMessageId).OnDelete(DeleteBehavior.SetNull);
    }
}
