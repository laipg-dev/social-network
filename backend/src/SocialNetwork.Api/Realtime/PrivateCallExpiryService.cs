using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Realtime;

/// <summary>Commits missed/stale private call transitions even when both users are offline.</summary>
public sealed class PrivateCallExpiryService(
    IServiceScopeFactory scopes, IHubContext<RealtimeHub> hub,
    ILogger<PrivateCallExpiryService> logger) : BackgroundService
{
    private static readonly TimeSpan RingTimeoutGrace = TimeSpan.Zero;
    private static readonly TimeSpan ActivityLease = TimeSpan.FromSeconds(75);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var startupScope = scopes.CreateScope();
            var startupDb = startupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var migrations = await startupDb.Database.GetAppliedMigrationsAsync(stoppingToken);
            if (!migrations.Contains("20261203062140_PrivateAudioCalls", StringComparer.Ordinal))
            {
                logger.LogInformation("Private call expiry service is idle until the private call migration is applied.");
                return;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Private call expiry service could not verify database migrations and will remain idle.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Private call expiry sweep failed."); }
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task ProcessExpiredAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();
        var liveKit = scope.ServiceProvider.GetRequiredService<ILiveKitProvider>();
        var now = DateTime.UtcNow;
        var candidates = await db.PrivateCalls.AsNoTracking()
            .Where(x => x.Status == "RINGING" && x.ExpiresAt <= now - RingTimeoutGrace
                || (x.Status == "CONNECTING" || x.Status == "CONNECTED") && x.LastActivityAt < now - ActivityLease)
            .OrderBy(x => x.CreatedAt).Take(100)
            .Select(x => new { x.Id, x.CallerId, x.CalleeId }).ToArrayAsync(ct);

        foreach (var candidate in candidates)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            foreach (var participant in new[] { candidate.CallerId, candidate.CalleeId }.Distinct().Order())
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({participant.ToString("N")}, 0))", ct);
            var call = await db.PrivateCalls.FirstOrDefaultAsync(x => x.Id == candidate.Id, ct);
            if (call is null) { await tx.RollbackAsync(ct); continue; }
            var expiredRing = call.Status == "RINGING" && call.ExpiresAt <= DateTime.UtcNow;
            var stale = call.Status is "CONNECTING" or "CONNECTED" && call.LastActivityAt < DateTime.UtcNow - ActivityLease;
            if (!expiredRing && !stale) { await tx.RollbackAsync(ct); continue; }
            call.Status = expiredRing ? "MISSED" : "ENDED";
            call.EndedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            try { await liveKit.ClosePrivateCallRoomAsync(call.LiveKitRoomName, ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Could not close LiveKit room for expired call {CallId}.", call.Id); }
            var eventName = expiredRing ? "PrivateCallMissed" : "PrivateCallEnded";
            var payload = new { callId = call.Id, call.ConversationId, call.CallerId, call.CalleeId, call.Status, call.EndedAt };
            await notifier.SendToUsersAsync([call.CallerId, call.CalleeId], eventName, payload, ct);
            await hub.Clients.Group($"direct_conversation:{call.ConversationId:N}").SendAsync(eventName, payload, ct);
            db.ChangeTracker.Clear();
        }
    }
}
