namespace SocialNetwork.Api.Services.Calls;

public interface IGroupCallService
{
    Task<GroupCallServiceResult> Start(Guid groupId, Guid userId, string? deviceId, CancellationToken ct);
    Task<GroupCallServiceResult> Active(Guid groupId, Guid userId, CancellationToken ct);
    Task<GroupCallServiceResult> Get(Guid groupId, Guid callId, Guid userId, CancellationToken ct);
    Task<GroupCallServiceResult> Join(Guid groupId, Guid userId, string? deviceId, CancellationToken ct);
    Task<GroupCallServiceResult> Leave(Guid groupId, Guid userId, CancellationToken ct);
    Task<GroupCallServiceResult> End(Guid groupId, Guid userId, CancellationToken ct);
}

public enum GroupCallResultKind
{
    Ok,
    NoContent,
    BadRequest,
    NotFound,
    Conflict,
    Forbid
}

public sealed record GroupCallServiceResult(GroupCallResultKind Kind, object? Body = null);
