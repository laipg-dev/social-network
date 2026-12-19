using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Moderation.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Infrastructure.Realtime;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class RealtimeInfrastructureTests
{
    [Fact]
    public async Task MultipleConnectionsRemainOnlineUntilFinalDisconnect()
    {
        var registry = new InMemoryRealtimeConnectionRegistry();
        var user = Guid.NewGuid();
        await registry.ConnectedAsync(user, "tab-1", DateTime.UtcNow.AddMinutes(5));
        await registry.ConnectedAsync(user, "tab-2", DateTime.UtcNow.AddMinutes(5));

        await registry.DisconnectedAsync(user, "tab-1");
        Assert.Equal(new[] { "tab-2" }, await registry.GetConnectionsAsync(user));
        await registry.DisconnectedAsync(user, "tab-2");
        Assert.Empty(await registry.GetConnectionsAsync(user));
        Assert.NotNull(await registry.GetLastSeenAsync(user));
    }

    [Fact]
    public async Task RevocationAndExpiryAreTrackedPerConnection()
    {
        var registry = new InMemoryRealtimeConnectionRegistry();
        var user = Guid.NewGuid();
        await registry.ConnectedAsync(user, "expired", DateTime.UtcNow.AddSeconds(-1));
        await registry.ConnectedAsync(user, "valid", DateTime.UtcNow.AddMinutes(5));

        Assert.Single(await registry.GetExpiredAsync(DateTime.UtcNow));
        Assert.Equal(new[] { "valid" }, await registry.GetConnectionsAsync(user));
        Assert.Equal(new[] { "expired", "valid" }.Order(), (await registry.RevokeUserAsync(user)).Order());
        Assert.Empty(await registry.GetConnectionsAsync(user));
    }

    [Fact]
    public async Task RemovingOneSubscriptionPreservesOtherResourceSubscriptions()
    {
        var registry = new InMemoryRealtimeConnectionRegistry();
        var community = $"community:{Guid.NewGuid():N}";
        var room = $"room:{Guid.NewGuid():N}";
        await registry.AddSubscriptionAsync("tab-1", community);
        await registry.AddSubscriptionAsync("tab-1", room);

        await registry.RemoveSubscriptionAsync("tab-1", room);

        Assert.Equal(new[] { community }, await registry.RemoveSubscriptionsAsync("tab-1"));
    }

    [Fact]
    public async Task SubscriptionAuthorizationRequiresMembershipAndRejectsBannedUser()
    {
        await using var db = CreateDb();
        var owner = new User { Username = "owner", Email = "owner@x.test" };
        var member = new User { Username = "member", Email = "member@x.test" };
        var outsider = new User { Username = "outsider", Email = "outsider@x.test" };
        var community = new Community { Owner = owner, OwnerId = owner.Id, Name = "Community", Slug = "community" };
        var room = new Room { Community = community, CommunityId = community.Id, Name = "private", IsPublic = false };
        db.AddRange(owner, member, outsider, community, room);
        db.CommunityMembers.Add(new CommunityMember { Community = community, CommunityId = community.Id, User = member, UserId = member.Id, Status = CommunityMemberStatus.Active });
        db.RoomMembers.Add(new RoomMember { Room = room, RoomId = room.Id, User = member, UserId = member.Id });
        await db.SaveChangesAsync();
        var auth = new RealtimeSubscriptionAuthorization(db);

        Assert.True(await auth.CanSubscribeAsync(member.Id, "ROOM", room.Id));
        Assert.False(await auth.CanSubscribeAsync(outsider.Id, "ROOM", room.Id));
        Assert.Contains(owner.Id, await auth.ResolveRecipientsAsync("ROOM", room.Id));

        db.CommunityBans.Add(new CommunityBan { CommunityId = community.Id, UserId = member.Id, BannedById = owner.Id });
        await db.SaveChangesAsync();
        Assert.False(await auth.CanSubscribeAsync(member.Id, "ROOM", room.Id));
        Assert.DoesNotContain(member.Id, await auth.ResolveRecipientsAsync("ROOM", room.Id));
    }

    [Fact]
    public async Task InactiveCommunityRejectsSubscriptionsAndRecipients()
    {
        await using var db = CreateDb();
        var owner = new User { Username = "owner", Email = "owner@x.test" };
        var member = new User { Username = "member", Email = "member@x.test" };
        var community = new Community { Owner = owner, OwnerId = owner.Id, Name = "Community", Slug = "community", Status = "CLOSED" };
        db.AddRange(owner, member, community);
        db.CommunityMembers.Add(new CommunityMember { Community = community, CommunityId = community.Id, User = member, UserId = member.Id, Status = CommunityMemberStatus.Active });
        await db.SaveChangesAsync();

        var auth = new RealtimeSubscriptionAuthorization(db);

        Assert.False(await auth.CanSubscribeAsync(member.Id, "COMMUNITY", community.Id));
        Assert.Empty(await auth.ResolveRecipientsAsync("COMMUNITY", community.Id));
    }

    [Fact]
    public async Task CoordinatorRoutesOnlyAuthorizedResourceRecipients()
    {
        var notifier = new RecordingNotifier();
        var resolver = new StaticResolver([Guid.NewGuid()]);
        var coordinator = new RealtimeCoordinator(notifier, resolver);
        var authorized = resolver.Users.Single();
        var unauthorized = Guid.NewGuid();
        var evt = new RealtimeEvent(Guid.NewGuid(), "Changed", 1, DateTime.UtcNow, null, "COMMUNITY", Guid.NewGuid().ToString(), new Dictionary<string, object?>());

        var deliveryResult = await coordinator.DeliverAsync(new RealtimeDelivery(evt, [authorized, unauthorized]));

        Assert.Equal(new[] { authorized }, notifier.Users);
        Assert.Equal(1, deliveryResult.RecipientCount);
        Assert.Equal(1, deliveryResult.ConnectionCount);
        Assert.Equal(evt.EventId, Assert.Single(notifier.EventIds));
    }

    [Fact]
    public async Task CoordinatorDistinguishesRecipientsWithoutConnections()
    {
        var notifier = new RecordingNotifier { ConnectionsPerSend = 0 };
        var resolver = new StaticResolver([Guid.NewGuid()]);
        var coordinator = new RealtimeCoordinator(notifier, resolver);
        var evt = new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, DateTime.UtcNow, null,
            "ROOM", Guid.NewGuid().ToString(), new Dictionary<string, object?>());

        var deliveryResult = await coordinator.DeliverAsync(
            new RealtimeDelivery(evt, resolver.Users));

        Assert.Equal(1, deliveryResult.RecipientCount);
        Assert.Equal(0, deliveryResult.ConnectionCount);
        Assert.Contains(resolver.Users.Single(), notifier.RoomRecipients);
    }

    [Fact]
    public async Task DurableEventIsWrittenToOutboxWithBusinessContextBeforeCommit()
    {
        await using var db = CreateDb();
        var publisher = new RealtimeEventPublisher(db, new RealtimeCoordinator(new RecordingNotifier(), new StaticResolver([])));
        var recipient = Guid.NewGuid();
        var evt = new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, DateTime.UtcNow, "corr-1", "ROOM", Guid.NewGuid().ToString(),
            new Dictionary<string, object?> { ["messageId"] = Guid.NewGuid() });

        await publisher.EnqueueDurableAsync(new RealtimeDelivery(evt, [recipient], true));
        Assert.Equal(0, await db.RealtimeOutboxMessages.CountAsync());
        await db.SaveChangesAsync();

        var row = await db.RealtimeOutboxMessages.SingleAsync();
        Assert.Equal(evt.EventId, row.Id);
        Assert.Contains("MessageCreated", row.PayloadJson);
        Assert.Contains(recipient.ToString(), row.RecipientUserIdsJson);
    }

    [Fact]
    public async Task ConversationOutboxFilteringExcludesRemovedMembersAndDoesNotExpandSnapshots()
    {
        await using var db = CreateDb();
        var groupId = Guid.NewGuid();
        var directId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var currentMember = Guid.NewGuid();
        var removedMember = Guid.NewGuid();
        var neverRecipient = Guid.NewGuid();
        db.ConversationMembers.AddRange(
            new ConversationMember { ConversationId = groupId, UserId = owner },
            new ConversationMember { ConversationId = groupId, UserId = currentMember },
            new ConversationMember { ConversationId = directId, UserId = owner },
            new ConversationMember { ConversationId = directId, UserId = currentMember });
        await db.SaveChangesAsync();

        var events = new[]
        {
            ConversationEvent("GroupMessageReceived", groupId),
            ConversationEvent("GroupMessageUpdated", groupId),
            ConversationEvent("GroupReadStateChanged", groupId),
            ConversationEvent("DirectMessageCreated", directId),
            new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, DateTime.UtcNow, null, "ROOM", Guid.NewGuid().ToString(), new Dictionary<string, object?>())
        };
        var saved = events.Take(4).ToDictionary(x => x.EventId, _ => new[] { owner, currentMember, removedMember });
        saved[events[0].EventId] = [owner, currentMember, removedMember, neverRecipient];

        var filtered = await ConversationOutboxRecipientFilter.FilterAsync(db, events, saved);

        Assert.Equal(new[] { owner, currentMember }, filtered[events[0].EventId]);
        Assert.Equal(new[] { owner, currentMember }, filtered[events[1].EventId]);
        Assert.Equal(new[] { owner, currentMember }, filtered[events[2].EventId]);
        Assert.Equal(new[] { owner, currentMember }, filtered[events[3].EventId]);
        Assert.DoesNotContain(removedMember, filtered[events[0].EventId]);
        Assert.DoesNotContain(neverRecipient, filtered[events[0].EventId]);
        Assert.DoesNotContain(events[4].EventId, filtered.Keys); // ROOM events keep their existing authorization path.
    }

    [Fact]
    public async Task ConversationOutboxFilteringDropsEventsForMissingOrInvalidConversations()
    {
        await using var db = CreateDb();
        var invalid = new RealtimeEvent(Guid.NewGuid(), "GroupMessageReceived", 1, DateTime.UtcNow, null,
            "DIRECT_CONVERSATION", "not-a-guid", new Dictionary<string, object?>());
        var missing = ConversationEvent("GroupMessageReceived", Guid.NewGuid());

        var filtered = await ConversationOutboxRecipientFilter.FilterAsync(db, [invalid, missing],
            new Dictionary<Guid, Guid[]> { [invalid.EventId] = [Guid.NewGuid()], [missing.EventId] = [Guid.NewGuid()] });

        Assert.Empty(filtered[invalid.EventId]);
        Assert.Empty(filtered[missing.EventId]);
    }

    private static RealtimeEvent ConversationEvent(string eventType, Guid conversationId) =>
        new(Guid.NewGuid(), eventType, 1, DateTime.UtcNow, null, "DIRECT_CONVERSATION", conversationId.ToString(), new Dictionary<string, object?>());

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        return new AppDbContext(options);
    }

    private sealed class StaticResolver(IReadOnlyCollection<Guid> users) : IRealtimeSubscriptionAuthorization
    {
        public IReadOnlyCollection<Guid> Users { get; } = users;
        public Task<bool> CanSubscribeAsync(Guid userId, string resourceType, Guid resourceId, CancellationToken cancellationToken = default) => Task.FromResult(Users.Contains(userId));
        public Task<IReadOnlyCollection<Guid>> ResolveRecipientsAsync(string resourceType, Guid resourceId, CancellationToken cancellationToken = default) => Task.FromResult(Users);
    }

    private sealed class RecordingNotifier : IRealtimeNotifier
    {
        public List<Guid> Users { get; } = [];
        public List<Guid> RoomRecipients { get; } = [];
        public List<Guid?> EventIds { get; } = [];
        public int ConnectionsPerSend { get; init; } = 1;
        public Task<int> SendToUserAsync(Guid userId, string eventName, object data, CancellationToken cancellationToken = default, Guid? eventId = null)
        {
            Users.Add(userId);
            EventIds.Add(eventId);
            return Task.FromResult(ConnectionsPerSend);
        }
        public Task SendToUsersAsync(IEnumerable<Guid> userIds, string eventName, object data, CancellationToken cancellationToken = default) { Users.AddRange(userIds); return Task.CompletedTask; }
        public Task SendToGroupAsync(string groupName, string eventName, object data, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SendToRoomAsync(Guid roomId, IEnumerable<Guid> recipientUserIds, string eventName, object data, CancellationToken cancellationToken = default, Guid? eventId = null)
        {
            var recipients = recipientUserIds.ToArray();
            RoomRecipients.AddRange(recipients);
            EventIds.Add(eventId);
            return Task.FromResult(recipients.Length == 0 ? 0 : ConnectionsPerSend);
        }
    }
}
