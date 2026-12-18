namespace SocialNetwork.Api.Services.Calls;

public interface IVoiceSessionService
{
    Task<VoiceSessionServiceResult> Register(Guid userId, VoiceSessionRegisterCommand request, CancellationToken ct);
    Task<VoiceSessionServiceResult> Heartbeat(Guid id, Guid userId, string? deviceId, CancellationToken ct);
    Task<VoiceSessionServiceResult> Microphone(Guid id, Guid userId, string? deviceId, VoiceSessionTransitionCommand request, CancellationToken ct);
    Task<VoiceSessionServiceResult> Release(Guid id, Guid userId, string? deviceId, VoiceSessionReleaseCommand request, CancellationToken ct);
    Task<VoiceSessionServiceResult> Reconcile(Guid id, Guid userId, string? deviceId, CancellationToken ct);
}

public sealed record VoiceSessionRegisterCommand(string SessionType, Guid ResourceId, string DeviceInstanceId);
public sealed record VoiceSessionTransitionCommand(bool Enabled, long Version, bool PreserveDesired = false, bool ReserveOnly = false);
public sealed record VoiceSessionReleaseCommand(long Version);

public enum VoiceSessionResultKind
{
    Ok,
    BadRequest,
    NotFound,
    Conflict,
    NoContent
}

public sealed record VoiceSessionServiceResult(VoiceSessionResultKind Kind, object? Body = null);
