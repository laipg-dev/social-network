using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Configurations.Messaging;

public sealed class VoiceSessionConfiguration : IEntityTypeConfiguration<VoiceSession>
{
    public void Configure(EntityTypeBuilder<VoiceSession> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.DeviceInstanceId).HasMaxLength(100).IsRequired();
        b.Property(x => x.SessionType).HasMaxLength(20).IsRequired();
        b.Property(x => x.LiveKitRoomName).HasMaxLength(100).IsRequired();
        b.Property(x => x.ParticipantIdentity).HasMaxLength(150).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.HasIndex(x => new { x.UserId, x.Status, x.LeaseExpiresAt });
        b.HasIndex(x => new { x.UserId, x.DeviceInstanceId, x.ResourceId }).IsUnique();
        b.HasIndex(x => x.ParticipantIdentity).IsUnique();
    }
}
