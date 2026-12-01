using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Notification.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Notification;

public sealed class RealtimeOutboxMessageConfiguration : IEntityTypeConfiguration<RealtimeOutboxMessage>
{
    public void Configure(EntityTypeBuilder<RealtimeOutboxMessage> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EventType).HasMaxLength(120).IsRequired();
        builder.Property(x => x.PayloadJson).IsRequired();
        builder.Property(x => x.RecipientUserIdsJson).IsRequired();
        builder.Property(x => x.LastError).HasMaxLength(2000);
        builder.HasIndex(x => new { x.DispatchedAtUtc, x.ProcessingUntilUtc, x.NextAttemptAtUtc, x.CreatedAtUtc });
    }
}
