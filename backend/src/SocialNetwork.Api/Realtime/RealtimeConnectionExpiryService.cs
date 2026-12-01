using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Application.Common.Realtime;

namespace SocialNetwork.Api.Realtime;

public sealed class RealtimeConnectionExpiryService(IRealtimeConnectionRegistry registry, IHubContext<RealtimeHub> hub, IServiceScopeFactory scopeFactory, ILogger<RealtimeConnectionExpiryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var expired = await registry.GetExpiredAsync(DateTime.UtcNow, stoppingToken);
                foreach (var (userId, connectionId) in expired)
                {
                    var groups = await registry.RemoveSubscriptionsAsync(connectionId, stoppingToken);
                    foreach (var group in groups) await hub.Groups.RemoveFromGroupAsync(connectionId, group, stoppingToken);
                    await hub.Clients.Client(connectionId).SendAsync("AuthenticationExpired", cancellationToken: stoppingToken);
                    await using var scope = scopeFactory.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<SocialNetwork.Application.Common.Realtime.IPresenceService>()
                        .DisconnectedAsync(userId, connectionId, stoppingToken);
                }
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                logger.LogError(ex, "Realtime connection expiry sweep failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
