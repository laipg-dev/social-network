using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Moderation.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Moderation;

public class ReportConfiguration : IEntityTypeConfiguration<Report>
{
    public void Configure(EntityTypeBuilder<Report> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TargetType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Reason).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(2000);
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        builder.Property(x => x.ResolutionDetails).HasMaxLength(2000);
        builder.HasOne(x => x.Reporter).WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SocialNetwork.Domain.Identity.Entities.User>().WithMany().HasForeignKey(x => x.AssignedModeratorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TargetType, x.TargetId });
        builder.HasIndex(x => new { x.ReporterId, x.TargetType, x.TargetId })
            .IsUnique().HasFilter("\"Status\" IN ('PENDING', 'UNDER_REVIEW', 'ESCALATED')");
        builder.HasIndex(x => new { x.Status, x.CreatedAt });
    }
}
