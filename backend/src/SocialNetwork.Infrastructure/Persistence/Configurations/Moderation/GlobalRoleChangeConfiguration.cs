using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Moderation.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Moderation;

public sealed class GlobalRoleChangeConfiguration : IEntityTypeConfiguration<GlobalRoleChange>
{
    public void Configure(EntityTypeBuilder<GlobalRoleChange> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.PreviousRole).HasMaxLength(20).IsRequired();
        builder.Property(x => x.NewRole).HasMaxLength(20).IsRequired();
        builder.HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.TargetUser).WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TargetUserId, x.CreatedAt });
    }
}
