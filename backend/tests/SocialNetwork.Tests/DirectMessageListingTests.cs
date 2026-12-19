using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Content.Messaging.DirectMessages;
using SocialNetwork.Application.Notifications;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Messaging;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Infrastructure.Realtime;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class DirectMessageListingTests
{
    [Fact]
    public async Task ListConversationsAsyncReturnsOnlyMembershipsAndMapsConversationSummaries()
    {
        await using var db = CreateDb();
        var alice = NewUser("alice");
        var bob = NewUser("bob");
        var carol = NewUser("carol");
        var outsider = NewUser("outsider");
        db.Users.AddRange(alice, bob, carol, outsider);

        var now = DateTime.UtcNow;
        var direct = new Conversation { Type = "DIRECT", LastMessageAt = now };
        direct.Members.Add(new ConversationMember { UserId = alice.Id, User = alice, LastReadAt = now.AddMinutes(-10) });
        direct.Members.Add(new ConversationMember { UserId = bob.Id, User = bob });
        direct.Messages.Add(new DirectMessage { SenderId = bob.Id, Sender = bob, Content = "Unread", CreatedAt = now.AddMinutes(-5) });
        direct.Messages.Add(new DirectMessage { SenderId = alice.Id, Sender = alice, Content = "Latest preview", CreatedAt = now });

        var group = new Conversation { Type = "GROUP", Name = "Project room", LastMessageAt = now.AddMinutes(-1) };
        group.Members.Add(new ConversationMember { UserId = alice.Id, User = alice });
        group.Members.Add(new ConversationMember { UserId = bob.Id, User = bob });
        group.Members.Add(new ConversationMember { UserId = carol.Id, User = carol });
        group.Messages.Add(new DirectMessage { SenderId = bob.Id, Sender = bob, Content = "Group update", CreatedAt = now.AddMinutes(-1) });

        var notAliceConversation = new Conversation { Type = "DIRECT", LastMessageAt = now.AddHours(1) };
        notAliceConversation.Members.Add(new ConversationMember { UserId = bob.Id, User = bob });
        notAliceConversation.Members.Add(new ConversationMember { UserId = carol.Id, User = carol });

        db.Conversations.AddRange(direct, group, notAliceConversation);
        await db.SaveChangesAsync();

        var summaries = await CreateService(db).ListConversationsAsync(alice.Id, default);

        Assert.Equal(new[] { direct.Id, group.Id }, summaries.Select(x => x.Id));

        var directSummary = summaries[0];
        Assert.Equal(bob.Id, directSummary.OtherUserId);
        Assert.Equal("bob", directSummary.OtherUsername);
        Assert.Equal("Latest preview", directSummary.LastMessage);
        Assert.Equal(now, directSummary.LastMessageAt);
        Assert.Equal(1, directSummary.UnreadCount);
        Assert.Equal("DIRECT", directSummary.Type);
        Assert.Null(directSummary.Name);
        Assert.Equal(2, directSummary.MemberCount);

        var groupSummary = summaries[1];
        Assert.Equal(Guid.Empty, groupSummary.OtherUserId);
        Assert.Equal("Project room", groupSummary.OtherUsername);
        Assert.Equal("Group update", groupSummary.LastMessage);
        Assert.Equal("GROUP", groupSummary.Type);
        Assert.Equal("Project room", groupSummary.Name);
        Assert.Equal(3, groupSummary.MemberCount);
        Assert.Equal(1, groupSummary.UnreadCount);
    }

    [Fact]
    public async Task ListConversationsAsyncReturnsEmptyListWhenUserHasNoConversations()
    {
        await using var db = CreateDb();
        var user = NewUser("lonely");
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var summaries = await CreateService(db).ListConversationsAsync(user.Id, default);

        Assert.Empty(summaries);
    }

    [Fact]
    public async Task DirectMessagesUseDisplayNameWithoutCreatingMessageNotificationsAndReadStateUpdates()
    {
        await using var db = CreateDb();
        var alice = NewUser("alice");
        alice.Profile = new UserProfile { User = alice, DisplayName = "Alice Display" };
        var bob = NewUser("bob");
        var outsider = NewUser("outsider");
        var conversation = new Conversation { Type = "DIRECT" };
        conversation.Members.Add(new ConversationMember { UserId = alice.Id, User = alice });
        conversation.Members.Add(new ConversationMember { UserId = bob.Id, User = bob });
        db.AddRange(alice, bob, outsider, conversation);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var first = await service.SendAsync(alice.Id, conversation.Id, "first", default);
        var second = await service.SendAsync(alice.Id, conversation.Id, "second", default);

        Assert.Equal("Alice Display", first.SenderName);
        Assert.Equal("alice", first.SenderUsername);
        Assert.Equal("Alice Display", Assert.Single((await service.HistoryAsync(
            bob.Id, conversation.Id, null, null, 20, default)).Items, x => x.Id == first.Id).SenderName);
        Assert.Equal("Alice Display", Assert.Single(await service.ListConversationsAsync(bob.Id, default)).OtherDisplayName);
        Assert.Equal(2, Assert.Single(await service.ListConversationsAsync(bob.Id, default)).UnreadCount);
        var sentEvent = await db.RealtimeOutboxMessages.FirstAsync(x =>
            x.EventType == "DirectMessageCreated" && x.PayloadJson.Contains(first.Id.ToString()));
        Assert.Contains("\"senderName\":\"Alice Display\"", sentEvent.PayloadJson);
        Assert.Empty(db.Notifications);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.HistoryAsync(outsider.Id, conversation.Id, null, null, 20, default));

        Assert.Equal(2, await service.MarkReadAsync(bob.Id, conversation.Id, default));
        Assert.Equal(0, Assert.Single(await service.ListConversationsAsync(bob.Id, default)).UnreadCount);
        Assert.Equal("second", second.Content);
        db.UserBlocks.Add(new UserBlock { BlockerId = bob.Id, BlockedId = alice.Id });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.HistoryAsync(bob.Id, conversation.Id, null, null, 20, default));
    }

    [Fact]
    public async Task GroupMessagesDoNotCreateNotificationsButGroupInvitesStillDo()
    {
        await using var db = CreateDb();
        var owner = NewUser("owner");
        var member = NewUser("member");
        db.AddRange(owner, member);
        await db.SaveChangesAsync();
        var notifications = new RecordingNotifications();
        var service = new DirectMessageService(
            db,
            new RealtimeEventPublisher(db, new NullCoordinator()),
            notifications: notifications);

        var group = await service.CreateGroupAsync(owner.Id,
            new CreateGroupConversationRequest("team", [member.Id]), default);
        Assert.Contains("GROUP_MEMBER_ADDED", notifications.Types);
        var notificationCount = notifications.Types.Count;
        var conversationId = group.Id;

        await service.SendAsync(owner.Id, conversationId, "group message", default);

        Assert.Equal(notificationCount, notifications.Types.Count);
        Assert.Empty(db.Notifications);
        Assert.Single((await service.HistoryAsync(member.Id, conversationId, null, null, 20, default)).Items);
    }

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
        .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private static User NewUser(string name) => new()
    {
        Email = $"{name}-{Guid.NewGuid():N}@test.invalid",
        Username = name,
        PasswordHash = "test"
    };

    private static DirectMessageService CreateService(AppDbContext db) =>
        new(db, new RealtimeEventPublisher(db, new NullCoordinator()));

    private sealed class RecordingNotifications : INotificationService
    {
        public List<string> Types { get; } = [];
        public Task QueueAsync(Guid recipientId, Guid? actorId, string type, string? title, string? content,
            string? referenceType, Guid? referenceId, string deduplicationKey, CancellationToken cancellationToken = default)
        {
            Types.Add(type);
            return Task.CompletedTask;
        }
        public Task<NotificationPage> GetPageAsync(Guid userId, int page, int pageSize, bool? unreadOnly, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<NotificationItem?> GetAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<int> MarkAllReadAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<bool> DeleteAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
    }

    private sealed class NullCoordinator : IRealtimeCoordinator
    {
        public Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) =>
            Task.FromResult((0, 0));
    }
}
