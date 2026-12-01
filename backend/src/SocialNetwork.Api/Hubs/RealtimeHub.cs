using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace SocialNetwork.Api.Hubs;

[Authorize]
public sealed class RealtimeHub(ICurrentUser currentUser, IRealtimeConnectionRegistry connections, IRealtimeSubscriptionAuthorization authorization, AppDbContext db, IPresenceService presence) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var exp = Context.User?.FindFirst("exp")?.Value;
        if (!currentUser.IsAuthenticated || !long.TryParse(exp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            || !await IsAccountUsableAsync(Context.ConnectionAborted))
        {
            Context.Abort();
            return;
        }
        await presence.ConnectedAsync(currentUser.UserId, Context.ConnectionId, DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime, Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    public async Task<bool> SubscribeResource(string resourceType, Guid resourceId)
    {
        if (!await EnsureConnectionValidAsync()) return false;
        if (!currentUser.IsAuthenticated || resourceId == Guid.Empty) return false;
        var type = resourceType.Trim().ToUpperInvariant();
        if (type is not ("COMMUNITY" or "ROOM" or "DIRECT_CONVERSATION")) return false;
        if (!await authorization.CanSubscribeAsync(currentUser.UserId, type, resourceId, Context.ConnectionAborted)) return false;
        var group = $"{type.ToLowerInvariant()}:{resourceId:N}";
        await Groups.AddToGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted);
        await connections.AddSubscriptionAsync(Context.ConnectionId, group, Context.ConnectionAborted);
        return true;
    }

    public async Task UnsubscribeResource(string resourceType, Guid resourceId)
    {
        if (!await EnsureConnectionValidAsync()) return;
        var type = resourceType.Trim().ToUpperInvariant();
        if (type is not ("COMMUNITY" or "ROOM" or "DIRECT_CONVERSATION")) return;
        var group = $"{type.ToLowerInvariant()}:{resourceId:N}";
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted);
        await connections.RemoveSubscriptionAsync(Context.ConnectionId, group, Context.ConnectionAborted);
    }

    public async Task RevokeMyConnections()
    {
        var ids = await presence.RevokeConnectionsAsync(currentUser.UserId, Context.ConnectionAborted);
        foreach (var id in ids)
        {
            var groups = await connections.RemoveSubscriptionsAsync(id, Context.ConnectionAborted);
            foreach (var group in groups) await Groups.RemoveFromGroupAsync(id, group, Context.ConnectionAborted);
            await Clients.Client(id).SendAsync("AuthenticationRevoked", cancellationToken: Context.ConnectionAborted);
        }
        Context.Abort();
    }

    private async Task<bool> EnsureConnectionValidAsync()
    {
        if (await connections.IsConnectionRevokedAsync(Context.ConnectionId, Context.ConnectionAborted))
        {
            Context.Abort();
            return false;
        }
        if (!await IsAccountUsableAsync(Context.ConnectionAborted))
        {
            Context.Abort();
            return false;
        }
        var exp = Context.User?.FindFirst("exp")?.Value;
        if (!long.TryParse(exp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            Context.Abort();
            return false;
        }
        return true;
    }

    private Task<bool> IsAccountUsableAsync(CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(x => x.Id == currentUser.UserId && x.IsActive
            && (x.SuspendedUntil == null || x.SuspendedUntil <= DateTime.UtcNow), ct);

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (currentUser.IsAuthenticated) await presence.DisconnectedAsync(currentUser.UserId, Context.ConnectionId);
        if (currentUser.IsAuthenticated && (await connections.GetConnectionsAsync(currentUser.UserId)).Count == 0)
        {
            var active = await db.GroupCallParticipants.Include(x => x.Call)
                .Where(x => x.UserId == currentUser.UserId && x.LeftAt == null && x.Call.Status == "ACTIVE").ToListAsync();
            foreach (var p in active)
            {
                p.LeftAt = DateTime.UtcNow;
                if (!await db.GroupCallParticipants.AnyAsync(x => x.CallId == p.CallId && x.LeftAt == null && x.UserId != currentUser.UserId))
                { p.Call.Status = "ENDED"; p.Call.EndedAt = p.LeftAt; }
            }
            if (active.Count > 0)
            {
                await db.SaveChangesAsync();
                foreach (var p in active)
                {
                    var group = $"direct_conversation:{p.Call.ConversationId:N}";
                    await Clients.Group(group).SendAsync("GroupCallParticipantLeft", new { callId = p.CallId, userId = currentUser.UserId });
                    if (p.Call.Status == "ENDED") await Clients.Group(group).SendAsync("GroupCallEnded", new { callId = p.CallId, p.Call.EndedAt });
                }
            }
        }
        var groups = await connections.RemoveSubscriptionsAsync(Context.ConnectionId);
        foreach (var group in groups) await Groups.RemoveFromGroupAsync(Context.ConnectionId, group);
        await base.OnDisconnectedAsync(exception);
    }
}
