using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Realtime;

/// <summary>Revalidates direct conversation outbox snapshots without expanding their recipients.</summary>
public static class ConversationOutboxRecipientFilter
{
    public static async Task<IReadOnlyDictionary<Guid, Guid[]>> FilterAsync(
        AppDbContext db,
        IReadOnlyList<RealtimeEvent> events,
        IReadOnlyDictionary<Guid, Guid[]> snapshots,
        CancellationToken cancellationToken = default)
    {
        var conversationIds = events
            .Where(x => string.Equals(x.ScopeType, "DIRECT_CONVERSATION", StringComparison.OrdinalIgnoreCase))
            .Select(x => Guid.TryParse(x.ScopeId, out var id) ? id : Guid.Empty)
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToArray();

        var memberships = conversationIds.Length == 0
            ? []
            : await db.ConversationMembers.AsNoTracking()
                .Where(x => conversationIds.Contains(x.ConversationId))
                .Select(x => new { x.ConversationId, x.UserId })
                .ToListAsync(cancellationToken);
        var currentMembers = memberships
            .GroupBy(x => x.ConversationId)
            .ToDictionary(x => x.Key, x => x.Select(m => m.UserId).ToHashSet());

        var result = new Dictionary<Guid, Guid[]>();
        foreach (var evt in events.Where(x => string.Equals(x.ScopeType, "DIRECT_CONVERSATION", StringComparison.OrdinalIgnoreCase)))
        {
            var authorized = Guid.TryParse(evt.ScopeId, out var conversationId)
                && currentMembers.TryGetValue(conversationId, out var members)
                ? members
                : null;
            var snapshot = snapshots.TryGetValue(evt.EventId, out var saved) ? saved : [];
            result[evt.EventId] = authorized is null
                ? []
                : snapshot.Distinct().Where(authorized.Contains).ToArray();
        }
        return result;
    }
}
