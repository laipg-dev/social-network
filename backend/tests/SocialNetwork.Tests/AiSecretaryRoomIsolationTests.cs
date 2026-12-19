using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Infrastructure.Authorization;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Domain.Moderation.Entities;
using SocialNetwork.Infrastructure.Messaging.Ai;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class AiSecretaryRoomIsolationTests
{
    [Fact]
    public async Task GeminiPromptContainsOnlyMessagesFromRequestedRoom()
    {
        var database = Guid.NewGuid().ToString("N");
        var (roomA, roomB, sender) = await SeedRoomsAsync(database);
        await SeedMessagesAsync(database,
            Message(roomA, sender, "PROJECT_ALPHA_SECRET", DateTime.UtcNow.AddMinutes(-2)),
            Message(roomB, sender, "PROJECT_BETA_SECRET", DateTime.UtcNow.AddMinutes(-1)));
        var handler = new CapturingGeminiHandler();

        var promptA = await GeneratePromptAsync(database, roomA, handler);
        var promptB = await GeneratePromptAsync(database, roomB, handler);

        Assert.Contains("PROJECT_ALPHA_SECRET", promptA, StringComparison.Ordinal);
        Assert.DoesNotContain("PROJECT_BETA_SECRET", promptA, StringComparison.Ordinal);
        Assert.Contains("PROJECT_BETA_SECRET", promptB, StringComparison.Ordinal);
        Assert.DoesNotContain("PROJECT_ALPHA_SECRET", promptB, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConcurrentGeminiRequestsKeepEachRoomsContextSeparate()
    {
        var database = Guid.NewGuid().ToString("N");
        var (roomA, roomB, sender) = await SeedRoomsAsync(database);
        await SeedMessagesAsync(database,
            Message(roomA, sender, "CONCURRENT_ALPHA_CONTEXT", DateTime.UtcNow),
            Message(roomB, sender, "CONCURRENT_BETA_CONTEXT", DateTime.UtcNow));
        var handler = new CapturingGeminiHandler();

        await Task.WhenAll(
            GeneratePromptAsync(database, roomA, handler),
            GeneratePromptAsync(database, roomB, handler));

        var prompts = handler.Prompts.ToArray();
        Assert.Equal(2, prompts.Length);
        Assert.Contains(prompts, prompt => prompt.Contains("CONCURRENT_ALPHA_CONTEXT", StringComparison.Ordinal)
            && !prompt.Contains("CONCURRENT_BETA_CONTEXT", StringComparison.Ordinal));
        Assert.Contains(prompts, prompt => prompt.Contains("CONCURRENT_BETA_CONTEXT", StringComparison.Ordinal)
            && !prompt.Contains("CONCURRENT_ALPHA_CONTEXT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SparseRoomDoesNotBorrowMessagesFromAnotherRoom()
    {
        var database = Guid.NewGuid().ToString("N");
        var (roomA, roomB, sender) = await SeedRoomsAsync(database);
        var rows = new List<RoomMessage>
        {
            Message(roomA, sender, "SPARSE_ROOM_ONLY", DateTime.UtcNow.AddDays(-1))
        };
        rows.AddRange(Enumerable.Range(0, 150).Select(i =>
            Message(roomB, sender, $"OTHER_ROOM_{i}_SECRET", DateTime.UtcNow.AddMinutes(i))));
        await SeedMessagesAsync(database, rows.ToArray());
        var handler = new CapturingGeminiHandler();

        var prompt = await GeneratePromptAsync(database, roomA, handler);

        Assert.Contains("SPARSE_ROOM_ONLY", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("OTHER_ROOM_", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WorkerDoesNotCallAiAfterRoomAccessHasBeenRevoked()
    {
        var database = Guid.NewGuid().ToString("N");
        var accessChecked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new CountingAiSecretary();
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddScoped<CommunityAuthorizationService>();
        services.AddScoped<ICommunityAuthorization>(sp =>
            new AccessObservingAuthorization(sp.GetRequiredService<CommunityAuthorizationService>(), accessChecked));
        services.AddSingleton<IRealtimeEventPublisher, NoopRealtimePublisher>();
        services.AddSingleton<IAiSecretaryService>(ai);
        await using var provider = services.BuildServiceProvider();
        var owner = NewUser("owner");
        var member = NewUser("member");
        var community = new Community { Owner = owner, OwnerId = owner.Id, Name = "Private access test", Slug = Guid.NewGuid().ToString("N") };
        var room = new Room { Community = community, CommunityId = community.Id, Name = "private", IsPublic = false };
        await using (var seedScope = provider.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AddRange(owner, member, community, room);
            db.CommunityMembers.Add(new CommunityMember
            {
                Community = community,
                CommunityId = community.Id,
                User = member,
                UserId = member.Id,
                Status = CommunityMemberStatus.Active
            });
            db.RoomMembers.Add(new RoomMember { Room = room, RoomId = room.Id, User = member, UserId = member.Id });
            await db.SaveChangesAsync();
        }

        var queue = new AiSecretaryQueue();
        using var worker = new AiSecretaryWorker(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AiSecretaryWorker>.Instance);
        var request = new AiSecretaryRequest(room.Id, member.Id, Guid.NewGuid(), "context?");
        Assert.True(queue.TryEnqueue(request));
        await using (var revokeScope = provider.CreateAsyncScope())
        {
            var db = revokeScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var grant = await db.RoomMembers.SingleAsync(x => x.RoomId == room.Id && x.UserId == member.Id);
            db.RoomMembers.Remove(grant);
            await db.SaveChangesAsync();
        }

        await worker.StartAsync(CancellationToken.None);
        Assert.False(await accessChecked.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(0, ai.CallCount);
    }

    [Fact]
    public async Task EmptyOrExcludedRoomHistoryNeverFallsBackToAnotherRoom()
    {
        var database = Guid.NewGuid().ToString("N");
        var (roomA, roomB, sender) = await SeedRoomsAsync(database);
        var roomADeleted = Message(roomA, sender, "DELETED_ROOM_A_SECRET", DateTime.UtcNow.AddMinutes(-3));
        roomADeleted.DeletedAt = DateTime.UtcNow;
        var roomAQuarantined = Message(roomA, sender, "QUARANTINED_ROOM_A_SECRET", DateTime.UtcNow.AddMinutes(-2));
        roomAQuarantined.QuarantinedAt = DateTime.UtcNow;
        var (communityId, bannedSenderId) = await AddBannedSenderAsync(database, roomA);
        await SeedMessagesAsync(database,
            roomADeleted,
            roomAQuarantined,
            Message(roomA, bannedSenderId, "BANNED_ROOM_A_SECRET", DateTime.UtcNow.AddSeconds(-30)),
            Message(roomB, sender, "ROOM_B_FALLBACK_SECRET", DateTime.UtcNow.AddMinutes(-1)));
        var handler = new CapturingGeminiHandler();

        var prompt = await GeneratePromptAsync(database, roomA, handler);
        var emptyRoom = await AddEmptyRoomAsync(database, communityId);
        var emptyPrompt = await GeneratePromptAsync(database, emptyRoom, handler);

        Assert.Contains("Lịch sử chat (mới nhất ở cuối):", prompt, StringComparison.Ordinal);
        Assert.Contains("Yêu cầu mới: summarize", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETED_ROOM_A_SECRET", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("QUARANTINED_ROOM_A_SECRET", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("BANNED_ROOM_A_SECRET", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("ROOM_B_FALLBACK_SECRET", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("ROOM_B_FALLBACK_SECRET", emptyPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain("PROJECT_ALPHA_SECRET", emptyPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoryQueryUsesOnlyLatest120VisibleMessagesAndKeepsChronologicalOrder()
    {
        var database = Guid.NewGuid().ToString("N");
        var (roomA, roomB, sender) = await SeedRoomsAsync(database);
        var rows = Enumerable.Range(0, 125)
            .Select(i => Message(roomA, sender, $"ORDERED_A_{i:D3}", DateTime.UtcNow.AddMinutes(i)))
            .Append(Message(roomB, sender, "SHOULD_NEVER_APPEAR", DateTime.UtcNow.AddDays(1)))
            .ToArray();
        await SeedMessagesAsync(database, rows);
        var handler = new CapturingGeminiHandler();

        var prompt = await GeneratePromptAsync(database, roomA, handler);
        var indices = Enumerable.Range(5, 120).Select(i => $"ORDERED_A_{i:D3}").ToArray();

        Assert.DoesNotContain("ORDERED_A_000", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("ORDERED_A_004", prompt, StringComparison.Ordinal);
        Assert.All(indices, item => Assert.Contains(item, prompt, StringComparison.Ordinal));
        Assert.True(prompt.IndexOf("ORDERED_A_005", StringComparison.Ordinal)
            < prompt.IndexOf("ORDERED_A_124", StringComparison.Ordinal));
        Assert.DoesNotContain("SHOULD_NEVER_APPEAR", prompt, StringComparison.Ordinal);
    }

    private static async Task<string> GeneratePromptAsync(string database, Guid roomId, CapturingGeminiHandler handler)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(database)
            .Options;
        await using var db = new AppDbContext(options);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GEMINI_API_KEY"] = "test-only-key",
            ["GEMINI_MODEL"] = "gemini-test-model"
        }).Build();
        var service = new GeminiAiSecretaryService(db, new TestHttpClientFactory(handler), configuration);

        await service.GenerateAsync(roomId, "summarize", CancellationToken.None);
        return handler.Prompts.Last();
    }

    private static async Task<(Guid RoomA, Guid RoomB, Guid SenderId)> SeedRoomsAsync(string database)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(database)
            .Options;
        await using var db = new AppDbContext(options);
        var owner = NewUser("owner");
        var sender = NewUser("sender");
        var community = new Community
        {
            Owner = owner,
            OwnerId = owner.Id,
            Name = "Isolation tests",
            Slug = Guid.NewGuid().ToString("N")
        };
        var roomA = new Room { Community = community, CommunityId = community.Id, Name = "room-a" };
        var roomB = new Room { Community = community, CommunityId = community.Id, Name = "room-b" };
        db.AddRange(owner, sender, community, roomA, roomB);
        await db.SaveChangesAsync();
        return (roomA.Id, roomB.Id, sender.Id);
    }

    private static async Task<(Guid CommunityId, Guid SenderId)> AddBannedSenderAsync(string database, Guid roomId)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(database).Options;
        await using var db = new AppDbContext(options);
        var room = await db.Rooms.Include(x => x.Community).ThenInclude(x => x.Owner).SingleAsync(x => x.Id == roomId);
        var sender = NewUser("banned");
        db.Users.Add(sender);
        db.CommunityBans.Add(new CommunityBan
        {
            Community = room.Community,
            CommunityId = room.CommunityId,
            User = sender,
            UserId = sender.Id,
            BannedBy = room.Community.Owner,
            BannedById = room.Community.OwnerId
        });
        await db.SaveChangesAsync();
        return (room.CommunityId, sender.Id);
    }

    private static async Task<Guid> AddEmptyRoomAsync(string database, Guid communityId)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(database).Options;
        await using var db = new AppDbContext(options);
        var community = await db.Communities.SingleAsync(x => x.Id == communityId);
        var room = new Room { Community = community, CommunityId = communityId, Name = $"empty-{Guid.NewGuid():N}" };
        db.Rooms.Add(room);
        await db.SaveChangesAsync();
        return room.Id;
    }

    private static async Task SeedMessagesAsync(string database, params RoomMessage[] messages)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(database)
            .Options;
        await using var db = new AppDbContext(options);
        var roomIds = messages.Select(x => x.RoomId).Distinct().ToArray();
        var rooms = await db.Rooms.Where(x => roomIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        var senderIds = messages.Select(x => x.SenderId).Distinct().ToArray();
        var senders = await db.Users.Where(x => senderIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        foreach (var message in messages)
        {
            message.Room = rooms[message.RoomId];
            message.Sender = senders[message.SenderId];
        }
        db.RoomMessages.AddRange(messages);
        await db.SaveChangesAsync();
    }

    private static RoomMessage Message(Guid roomId, Guid senderId, string content, DateTime createdAt) =>
        new() { RoomId = roomId, SenderId = senderId, Content = content, CreatedAt = createdAt };

    private static User NewUser(string prefix) => new()
    {
        Username = $"{prefix}-{Guid.NewGuid():N}"[..20],
        Email = $"{Guid.NewGuid():N}@test.invalid",
        PasswordHash = "test"
    };

    private sealed class CapturingGeminiHandler : HttpMessageHandler
    {
        private readonly ConcurrentQueue<string> _prompts = new();
        public IReadOnlyCollection<string> Prompts => _prompts.ToArray();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(body);
            var prompt = document.RootElement.GetProperty("contents")[0]
                .GetProperty("parts")[0].GetProperty("text").GetString()!;
            _prompts.Enqueue(prompt);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"candidates":[{"content":{"parts":[{"text":"test response"}]}}]}""",
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://gemini.test")
        };
    }

    private sealed class AccessObservingAuthorization(
        CommunityAuthorizationService inner,
        TaskCompletionSource<bool> accessChecked) : ICommunityAuthorization
    {
        public Task<CommunityAccess> GetAccessAsync(Guid communityId, Guid userId, CancellationToken cancellationToken = default) =>
            inner.GetAccessAsync(communityId, userId, cancellationToken);
        public Task<CommunityAccess> RequireCommunityPermissionAsync(Guid communityId, Guid userId, string permission, CancellationToken cancellationToken = default) =>
            inner.RequireCommunityPermissionAsync(communityId, userId, permission, cancellationToken);
        public async Task<RoomAccess> GetRoomAccessAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default)
        {
            var access = await inner.GetRoomAccessAsync(roomId, userId, cancellationToken);
            accessChecked.TrySetResult(access.CanView);
            return access;
        }
        public Task<IReadOnlyDictionary<Guid, RoomAccess>> GetRoomAccessesAsync(Guid communityId, Guid userId, IReadOnlyCollection<Guid> roomIds, CancellationToken cancellationToken = default) =>
            inner.GetRoomAccessesAsync(communityId, userId, roomIds, cancellationToken);
        public Task<RoomAccess> RequireRoomPermissionAsync(Guid roomId, Guid userId, string permission, CancellationToken cancellationToken = default) =>
            inner.RequireRoomPermissionAsync(roomId, userId, permission, cancellationToken);
    }

    private sealed class CountingAiSecretary : IAiSecretaryService
    {
        private int _callCount;
        public int CallCount => Volatile.Read(ref _callCount);
        public Task<string> GenerateAsync(Guid roomId, string question, CancellationToken ct)
        {
            Interlocked.Increment(ref _callCount);
            return Task.FromResult("unexpected");
        }
    }

    private sealed class NoopRealtimePublisher : IRealtimeEventPublisher
    {
        public Task PublishTransientAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EnqueueDurableAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
