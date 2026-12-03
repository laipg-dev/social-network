using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Realtime;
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

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);

    private static User NewUser(string name) => new()
    {
        Email = $"{name}-{Guid.NewGuid():N}@test.invalid",
        Username = name,
        PasswordHash = "test"
    };

    private static DirectMessageService CreateService(AppDbContext db) =>
        new(db, new RealtimeEventPublisher(db, new NullCoordinator()));

    private sealed class NullCoordinator : IRealtimeCoordinator
    {
        public Task DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
