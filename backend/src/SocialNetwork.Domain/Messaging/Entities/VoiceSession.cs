namespace SocialNetwork.Domain.Messaging.Entities;

/// <summary>Backend lease for one authenticated device's LiveKit voice participant.</summary>
public sealed class VoiceSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string DeviceInstanceId { get; set; } = string.Empty;
    public string SessionType { get; set; } = string.Empty;
    public Guid ResourceId { get; set; }
    public string LiveKitRoomName { get; set; } = string.Empty;
    public string ParticipantIdentity { get; set; } = string.Empty;
    public bool MicrophoneDesired { get; set; }
    public bool MicrophoneEffective { get; set; }
    public string Status { get; set; } = "ACTIVE";
    public DateTime LeaseExpiresAt { get; set; }
    public DateTime LastHeartbeatAt { get; set; }
    public long Version { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
