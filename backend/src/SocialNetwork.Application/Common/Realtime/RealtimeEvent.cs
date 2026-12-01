namespace SocialNetwork.Application.Common.Realtime;

public sealed record RealtimeEvent(
    Guid EventId,
    string EventType,
    int Version,
    DateTime OccurredAtUtc,
    string? CorrelationId,
    string ScopeType,
    string ScopeId,
    IReadOnlyDictionary<string, object?> Payload);

public sealed record RealtimeDelivery(
    RealtimeEvent Event,
    IReadOnlyCollection<Guid> RecipientUserIds,
    bool IsDurable = false);
