using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Content.Entities;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Moderation.Entities;
using SocialNetwork.Application.Content.Posts.Services;
using SocialNetwork.Infrastructure.Identity;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Infrastructure.Persistence.Repositories;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class PostAccessServiceTests
{
    [Fact]
    public async Task ProfilePostListingUsesTargetUserAndPreservesVisibilityStatusAndPaging()
    {
        await using var db = CreateDb();
        var author = new User { Username = "profile-author", Email = "profile-author@example.test" };
        var friend = new User { Username = "profile-friend", Email = "profile-friend@example.test" };
        var follower = new User { Username = "profile-follower", Email = "profile-follower@example.test" };
        var blockedViewer = new User { Username = "profile-blocked", Email = "profile-blocked@example.test" };
        var stranger = new User { Username = "profile-stranger", Email = "profile-stranger@example.test" };
        var posts = new[]
        {
            new Post { Author = author, AuthorId = author.Id, Content = "public", Visibility = "PUBLIC", CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new Post { Author = author, AuthorId = author.Id, Content = "friends", Visibility = "FRIENDS", CreatedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) },
            new Post { Author = author, AuthorId = author.Id, Content = "private", Visibility = "PRIVATE", CreatedAt = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc) },
            new Post { Author = author, AuthorId = author.Id, Content = "deleted", Visibility = "PUBLIC", Status = "DELETED", CreatedAt = new DateTime(2026, 1, 4, 0, 0, 0, DateTimeKind.Utc) },
            new Post { Author = author, AuthorId = author.Id, Content = "quarantined", Visibility = "PUBLIC", QuarantinedAt = DateTime.UtcNow, CreatedAt = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc) },
            new Post { Author = stranger, AuthorId = stranger.Id, Content = "not the profile owner", Visibility = "PUBLIC" }
        };
        db.AddRange(author, friend, follower, blockedViewer, stranger);
        db.FriendRequests.Add(new FriendRequest { Sender = author, SenderId = author.Id, Receiver = friend, ReceiverId = friend.Id, Status = "ACCEPTED" });
        db.Follows.Add(new Follow { Follower = follower, FollowerId = follower.Id, Following = author, FollowingId = author.Id });
        db.UserBlocks.Add(new UserBlock { BlockerId = author.Id, BlockedId = blockedViewer.Id });
        db.AddRange(posts);
        await db.SaveChangesAsync();

        var repository = new PostRepository(db);
        var service = new PostService(repository, new PostAccessService(db), null!);

        var ownFirstPage = await service.GetByUserAsync(author.Id, author.Id, 1, 2);
        Assert.Equal(3, ownFirstPage.TotalCount);
        Assert.Equal(2, ownFirstPage.TotalPages);
        Assert.Equal(new[] { "private", "friends" }, ownFirstPage.Items.Select(post => post.Content));
        Assert.All(ownFirstPage.Items, post => Assert.Equal(author.Id, post.AuthorId));
        Assert.Equal("public", Assert.Single((await service.GetByUserAsync(author.Id, author.Id, 2, 2)).Items).Content);

        var friendPosts = await service.GetByUserAsync(author.Id, friend.Id, 1, 20);
        Assert.Equal(new[] { "friends", "public" }, friendPosts.Items.Select(post => post.Content));
        Assert.Equal(2, friendPosts.TotalCount);

        var followerPosts = await service.GetByUserAsync(author.Id, follower.Id, 1, 20);
        Assert.Equal(new[] { "public" }, followerPosts.Items.Select(post => post.Content));

        var strangerPosts = await service.GetByUserAsync(author.Id, stranger.Id, 1, 20);
        Assert.Equal(new[] { "public" }, strangerPosts.Items.Select(post => post.Content));

        var blockedPosts = await service.GetByUserAsync(author.Id, blockedViewer.Id, 1, 20);
        Assert.Empty(blockedPosts.Items);
        Assert.Equal(0, blockedPosts.TotalCount);
    }

    [Fact]
    public async Task PublicCommunityPostIsVisibleToGuestAndRepositoryResultsMatchAccess()
    {
        await using var db = CreateDb();
        var owner = new User { Username = "owner", Email = "owner@example.test" };
        var author = new User { Username = "author", Email = "author@example.test" };
        var community = new Community { Owner = owner, OwnerId = owner.Id, Name = "Public", Slug = "public", IsPublic = true };
        var post = new Post { Author = author, AuthorId = author.Id, Community = community, CommunityId = community.Id, Visibility = "PUBLIC" };
        db.AddRange(owner, author, community, post);
        await db.SaveChangesAsync();

        await new PostAccessService(db).EnsureCanViewAsync(post.Id, null, default);
        var repository = new PostRepository(db);
        var page = await repository.GetPageAsync(null, 1, 20, null);
        Assert.Contains(page, item => item.Id == post.Id);
        Assert.Equal(1, await repository.CountAsync(null, null));
    }

    [Fact]
    public async Task AcceptedFriendshipGrantsFriendsVisibilityButPendingAndBlockDoNot()
    {
        await using var db = CreateDb();
        var author = new User { Username = "author", Email = "author@example.test" };
        var viewer = new User { Username = "viewer", Email = "viewer@example.test" };
        var post = new Post { Author = author, AuthorId = author.Id, Visibility = "FRIENDS" };
        var friendship = new FriendRequest { Sender = author, SenderId = author.Id, Receiver = viewer, ReceiverId = viewer.Id, Status = "PENDING" };
        db.AddRange(author, viewer, post, friendship);
        await db.SaveChangesAsync();
        var access = new PostAccessService(db);

        await Assert.ThrowsAsync<NotFoundException>(() => access.EnsureCanViewAsync(post.Id, viewer.Id, default));
        friendship.Status = "ACCEPTED";
        await db.SaveChangesAsync();
        await access.EnsureCanViewAsync(post.Id, viewer.Id, default);

        db.UserBlocks.Add(new UserBlock { BlockerId = viewer.Id, BlockedId = author.Id });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => access.EnsureCanViewAsync(post.Id, viewer.Id, default));
    }

    [Fact]
    public async Task QuarantineAndActiveCommunityBanOverridePublicVisibility()
    {
        await using var db = CreateDb();
        var owner = new User { Username = "owner", Email = "owner@example.test" };
        var author = new User { Username = "author", Email = "author@example.test" };
        var viewer = new User { Username = "viewer", Email = "viewer@example.test" };
        var community = new Community { Owner = owner, OwnerId = owner.Id, Name = "Public", Slug = "public", IsPublic = true };
        var post = new Post { Author = author, AuthorId = author.Id, Community = community, CommunityId = community.Id, Visibility = "PUBLIC" };
        db.AddRange(owner, author, viewer, community, post);
        await db.SaveChangesAsync();
        var access = new PostAccessService(db);
        await access.EnsureCanViewAsync(post.Id, viewer.Id, default);

        db.CommunityBans.Add(new CommunityBan { CommunityId = community.Id, UserId = viewer.Id, BannedById = owner.Id, Community = community, User = viewer, BannedBy = owner });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => access.EnsureCanViewAsync(post.Id, viewer.Id, default));

        db.CommunityBans.RemoveRange(db.CommunityBans);
        post.QuarantinedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => access.EnsureCanViewAsync(post.Id, viewer.Id, default));
    }

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        return new AppDbContext(options);
    }
}
