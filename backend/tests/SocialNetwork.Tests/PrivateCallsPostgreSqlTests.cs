using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Api.Services.Calls;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

[CollectionDefinition("Private calls PostgreSQL", DisableParallelization = true)]
public sealed class PrivateCallsPostgreSqlCollection { }

internal sealed class PrivateCallsPostgreSqlFactAttribute : FactAttribute
{
    public PrivateCallsPostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION")))
            Skip = "Set G2_POSTGRES_TEST_CONNECTION to the dedicated disposable PostgreSQL database on port 55432.";
    }
}

[Collection("Private calls PostgreSQL")]
public sealed class PrivateCallsPostgreSqlTests
{
    private static readonly string? Connection = Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION");

    [PrivateCallsPostgreSqlFact]
    public async Task SimultaneousReverseCallsCreateOnlyOneActiveCall()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var (conversation, a, b) = await fixture.SeedDirectAsync();
        var results = await Task.WhenAll(
            fixture.Controller(a).Start(conversation, default),
            fixture.Controller(b).Start(conversation, default));
        Assert.Single(results.OfType<OkObjectResult>());
        Assert.Single(results.OfType<ConflictObjectResult>());
        await using var db = fixture.Context();
        Assert.Equal(1, await db.PrivateCalls.CountAsync(x => (x.CallerId == a || x.CalleeId == a || x.CallerId == b || x.CalleeId == b)
            && (x.Status == "RINGING" || x.Status == "CONNECTING" || x.Status == "CONNECTED")));
    }

    [PrivateCallsPostgreSqlFact]
    public async Task AcceptAndCancelRaceCommitsOnlyOneTransition()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var (conversation, caller, callee) = await fixture.SeedDirectAsync();
        var call = new PrivateCall { ConversationId = conversation, CallerId = caller, CalleeId = callee,
            LiveKitRoomName = $"private-{Guid.NewGuid():N}", ExpiresAt = DateTime.UtcNow.AddSeconds(45) };
        await using (var db = fixture.Context()) { db.PrivateCalls.Add(call); await db.SaveChangesAsync(); }

        var results = await Task.WhenAll(
            fixture.Controller(callee).Accept(call.Id, default),
            fixture.Controller(caller).Cancel(call.Id, default));
        var accepted = results[0] is OkObjectResult;
        var cancelled = results[1] is NoContentResult;
        Assert.NotEqual(accepted, cancelled);
        await using var verify = fixture.Context();
        var persisted = await verify.PrivateCalls.SingleAsync(x => x.Id == call.Id);
        Assert.Equal(accepted ? "CONNECTING" : "CANCELLED", persisted.Status);
    }

    [PrivateCallsPostgreSqlFact]
    public async Task ExpiredIncomingCallBecomesMissedAndCannotBeAccepted()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var (conversation, caller, callee) = await fixture.SeedDirectAsync();
        var call = new PrivateCall { ConversationId = conversation, CallerId = caller, CalleeId = callee,
            LiveKitRoomName = $"private-{Guid.NewGuid():N}", ExpiresAt = DateTime.UtcNow.AddSeconds(-1) };
        await using (var db = fixture.Context()) { db.PrivateCalls.Add(call); await db.SaveChangesAsync(); }

        Assert.IsType<NoContentResult>(await fixture.Controller(callee).Active(default));
        Assert.IsType<ConflictObjectResult>(await fixture.Controller(callee).Accept(call.Id, default));
        await using var verify = fixture.Context();
        Assert.Equal("MISSED", (await verify.PrivateCalls.SingleAsync(x => x.Id == call.Id)).Status);
    }

    [PrivateCallsPostgreSqlFact]
    public async Task NonParticipantCannotMintPrivateCallToken()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var (conversation, caller, callee) = await fixture.SeedDirectAsync();
        var call = new PrivateCall { ConversationId = conversation, CallerId = caller, CalleeId = callee,
            LiveKitRoomName = $"private-{Guid.NewGuid():N}", Status = "CONNECTING", ExpiresAt = DateTime.UtcNow.AddSeconds(45) };
        await using (var db = fixture.Context()) { db.PrivateCalls.Add(call); await db.SaveChangesAsync(); }

        Assert.IsType<NotFoundResult>(await fixture.Controller(Guid.NewGuid()).Token(call.Id, default));
    }

    private sealed class Fixture(string connection) : IAsyncDisposable
    {
        private readonly ServiceProvider services = CreateServices();
        private static ServiceProvider CreateServices()
        {
            var collection = new ServiceCollection();
            collection.AddLogging(); collection.AddSignalR();
            return collection.BuildServiceProvider();
        }
        public static async Task<Fixture> CreateAsync(string connection)
        {
            var parsed = new NpgsqlConnectionStringBuilder(connection);
            if (parsed.Port != 55432 || parsed.Database != "social_network_m4_test")
                throw new InvalidOperationException("Private call tests only permit the dedicated social_network_m4_test database on port 55432.");
            var fixture = new Fixture(connection);
            await using var db = fixture.Context();
            await db.Database.MigrateAsync();
            return fixture;
        }
        public AppDbContext Context()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(new NpgsqlConnectionStringBuilder(connection)
                { ApplicationName = $"private-call-test-{Guid.NewGuid():N}", Pooling = false }.ConnectionString).Options;
            return new AppDbContext(options);
        }
        public PrivateCallsController Controller(Guid userId)
        {
            var service = new PrivateCallService(Context(), new StubUser(userId), new StubLiveKit(), new StubCoordinator(),
                new StubNotifier(), services.GetRequiredService<IHubContext<RealtimeHub>>(), services.GetRequiredService<ILogger<PrivateCallService>>());
            var controller = new PrivateCallsController(service);
            var http = new DefaultHttpContext();
            http.Request.Headers["X-Voice-Device-Id"] = "private-call-test-device";
            controller.ControllerContext = new ControllerContext { HttpContext = http };
            return controller;
        }
        public async Task<(Guid ConversationId, Guid CallerId, Guid CalleeId)> SeedDirectAsync()
        {
            var a = NewUser(); var b = NewUser();
            var conversation = new Conversation { Type = "DIRECT", DirectPairKey = $"{a.Id:N}:{b.Id:N}" };
            conversation.Members.Add(new ConversationMember { UserId = a.Id });
            conversation.Members.Add(new ConversationMember { UserId = b.Id });
            await using var db = Context(); db.Users.AddRange(a, b); db.Conversations.Add(conversation); await db.SaveChangesAsync();
            return (conversation.Id, a.Id, b.Id);
        }
        private static User NewUser() => new() { Email = $"{Guid.NewGuid():N}@private-call.test", Username = $"u{Guid.NewGuid():N}"[..20], PasswordHash = "test" };
        public ValueTask DisposeAsync() => services.DisposeAsync();
    }

    private sealed class StubUser(Guid id) : ICurrentUser
    { public Guid UserId => id; public string? Email => null; public string? Username => null; public bool IsAuthenticated => true; }
    private sealed class StubNotifier : IRealtimeNotifier
    {
        public Task<int> SendToUserAsync(Guid userId, string eventName, object data, CancellationToken cancellationToken = default, Guid? eventId = null) => Task.FromResult(0);
        public Task SendToUsersAsync(IEnumerable<Guid> userIds, string eventName, object data, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SendToGroupAsync(string groupName, string eventName, object data, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SendToRoomAsync(Guid roomId, IEnumerable<Guid> recipientUserIds, string eventName, object data, CancellationToken cancellationToken = default, Guid? eventId = null) => Task.FromResult(0);
    }
    private sealed class StubLiveKit : ILiveKitProvider
    {
        public Task<object> CreateOrGetParticipantAccessAsync(string roomName, Guid userId, string participantIdentity, Guid? callId, CancellationToken cancellationToken) => Task.FromResult<object>(new { callId, room = roomName, token = "test", liveKitUrl = "ws://test", tokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(1) });
        public Task ClosePrivateCallRoomAsync(string roomName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> MuteUserAudioAndVerifyAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool?> IsUserAudioUnmutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken cancellationToken) => Task.FromResult<bool?>(true);
        public Task<bool> MuteParticipantAudioAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> SetParticipantAudioMutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, bool muted, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> RemoveParticipantAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken cancellationToken) => Task.FromResult(true);
    }
    private sealed class StubCoordinator : IVoiceSessionTokenService
    {
        public Task<VoiceSessionTokenResult> RegisterAndIssueAsync(Guid userId, string deviceId, string type, Guid resourceId, string room, Guid? callId, CancellationToken ct) =>
            Task.FromResult(VoiceSessionTokenResult.Success(new { callId, room, token = "test", liveKitUrl = "ws://test", tokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(1), sessionId = Guid.NewGuid(), version = 1L }));
    }
}
