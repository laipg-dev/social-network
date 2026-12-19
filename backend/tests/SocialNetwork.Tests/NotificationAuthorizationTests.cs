using System.Collections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Domain.Moderation.Entities;
using SocialNetwork.Domain.Notification.Entities;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class NotificationAuthorizationTests
{
    [Fact]
    public async Task ActiveMemberCanReadPublicRoomNotificationAndUnreadCount()
    {
        await using var fx = await Fixture.CreateAsync(isPublicRoom: true, grant: false);

        var result = await fx.GetAsync();

        Assert.Equal(new[] { fx.Notification.Id }, result.Ids);
        Assert.Equal(1, result.UnreadCount);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task LeavingCommunityHidesNotificationAndDoesNotMarkItRead()
    {
        await using var fx = await Fixture.CreateAsync(isPublicRoom: true, grant: false);
        fx.Member.Status = CommunityMemberStatus.Left;
        await fx.Db.SaveChangesAsync();

        var result = await fx.GetAsync();
        var markRead = await fx.Controller.MarkRead(fx.Notification.Id, default);

        Assert.Empty(result.Ids);
        Assert.Equal(0, result.UnreadCount);
        Assert.IsType<NotFoundResult>(markRead);
        Assert.False(fx.Notification.IsRead);
    }

    [Fact]
    public async Task ActiveBanHidesNotificationEvenWhenMembershipAndGrantRemain()
    {
        await using var fx = await Fixture.CreateAsync(isPublicRoom: false, grant: true);
        fx.Db.CommunityBans.Add(new CommunityBan
        {
            CommunityId = fx.Community.Id,
            UserId = fx.Recipient.Id,
            BannedById = fx.Owner.Id
        });
        await fx.Db.SaveChangesAsync();

        var result = await fx.GetAsync();

        Assert.Empty(result.Ids);
        Assert.Equal(0, result.UnreadCount);
    }

    [Fact]
    public async Task BanOnRoomMessageAuthorSuppressesOtherRecipientsNotification()
    {
        await using var fx = await Fixture.CreateAsync(isPublicRoom: true, grant: false);
        fx.Db.CommunityBans.Add(new CommunityBan
        {
            CommunityId = fx.Community.Id,
            UserId = fx.Actor.Id,
            BannedById = fx.Owner.Id
        });
        await fx.Db.SaveChangesAsync();

        var result = await fx.GetAsync();

        Assert.Empty(result.Ids);
        Assert.Equal(0, result.UnreadCount);
        Assert.Null(fx.Notification.SuppressedAt);
    }

    [Fact]
    public async Task PrivateRoomGrantIsRequiredEvenForRoomManagers()
    {
        await using var fx = await Fixture.CreateAsync(isPublicRoom: false, grant: true);
        Assert.Equal(new[] { fx.Notification.Id }, (await fx.GetAsync()).Ids);

        fx.Db.RoomMembers.RemoveRange(fx.Db.RoomMembers);
        await fx.Db.SaveChangesAsync();
        Assert.Empty((await fx.GetAsync()).Ids);

        var permission = new Permission { Code = CommunityPermissions.RoomManage };
        var role = new CommunityRole { CommunityId = fx.Community.Id, Name = "room manager" };
        var memberRole = new CommunityMemberRole
        {
            CommunityId = fx.Community.Id,
            UserId = fx.Recipient.Id,
            Role = role,
            CommunityMember = fx.Member
        };
        var rolePermission = new RolePermission { Role = role, Permission = permission };
        fx.Db.AddRange(permission, role, memberRole, rolePermission);
        await fx.Db.SaveChangesAsync();

        var managerFeed = await fx.GetAsync();
        Assert.Empty(managerFeed.Ids);
        Assert.Equal(0, managerFeed.UnreadCount);
        Assert.Equal(0, managerFeed.TotalCount);
    }

    [Fact]
    public async Task PublicRoomStillRequiresActiveMemberAndBlockAndContentFiltersRemain()
    {
        await using var fx = await Fixture.CreateAsync(isPublicRoom: true, grant: false);
        fx.Db.UserBlocks.Add(new UserBlock { BlockerId = fx.Recipient.Id, BlockedId = fx.Actor.Id });
        await fx.Db.SaveChangesAsync();
        Assert.Empty((await fx.GetAsync()).Ids);
        fx.Db.UserBlocks.RemoveRange(fx.Db.UserBlocks);

        fx.Message.QuarantinedAt = DateTime.UtcNow;
        await fx.Db.SaveChangesAsync();
        Assert.Empty((await fx.GetAsync()).Ids);
    }

    [Fact]
    public async Task VisiblePaginationAndReadAllExcludeInaccessibleRoomNotifications()
    {
        await using var fx = await Fixture.CreateAsync(isPublicRoom: false, grant: true);
        var inaccessibleRoom = new Room
        {
            CommunityId = fx.Community.Id,
            Community = fx.Community,
            Name = "private without grant",
            IsPublic = false
        };
        var hiddenMessage = new RoomMessage { Room = inaccessibleRoom, SenderId = fx.Actor.Id, Content = "hidden" };
        var hiddenNotification = new Notification
        {
            UserId = fx.Recipient.Id,
            ActorId = fx.Actor.Id,
            Type = "ROOM_MENTION",
            ReferenceType = "ROOM_MESSAGE",
            ReferenceId = hiddenMessage.Id,
            CreatedAt = DateTime.UtcNow.AddMinutes(1)
        };
        fx.Db.AddRange(inaccessibleRoom, hiddenMessage, hiddenNotification);
        await fx.Db.SaveChangesAsync();

        var page = await fx.GetAsync(page: 1, pageSize: 1);
        Assert.Equal(new[] { fx.Notification.Id }, page.Ids);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(1, page.UnreadCount);

        fx.Db.RoomMembers.RemoveRange(fx.Db.RoomMembers);
        await fx.Db.SaveChangesAsync();
        await fx.Controller.MarkAllRead(default);
        Assert.False(fx.Notification.IsRead);
        Assert.False(hiddenNotification.IsRead);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(AppDbContext db, Guid userId, User owner, User recipient, User actor,
            Community community, CommunityMember member, Room room, RoomMessage message, Notification notification)
        {
            Db = db; Owner = owner; Recipient = recipient; Actor = actor; Community = community;
            Member = member; Room = room; Message = message; Notification = notification;
            Controller = new NotificationsController(db, new CurrentUser(userId));
        }

        public AppDbContext Db { get; }
        public User Owner { get; }
        public User Recipient { get; }
        public User Actor { get; }
        public Community Community { get; }
        public CommunityMember Member { get; }
        public Room Room { get; }
        public RoomMessage Message { get; }
        public Notification Notification { get; }
        public NotificationsController Controller { get; }

        public static async Task<Fixture> CreateAsync(bool isPublicRoom, bool grant)
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
            var owner = new User { Username = "owner", Email = $"owner-{Guid.NewGuid():N}@test.invalid" };
            var recipient = new User { Username = "recipient", Email = $"recipient-{Guid.NewGuid():N}@test.invalid" };
            var actor = new User { Username = "actor", Email = $"actor-{Guid.NewGuid():N}@test.invalid" };
            var community = new Community { Owner = owner, OwnerId = owner.Id, Name = "community", Slug = Guid.NewGuid().ToString("N") };
            var member = new CommunityMember
            {
                Community = community, CommunityId = community.Id,
                User = recipient, UserId = recipient.Id, Status = CommunityMemberStatus.Active
            };
            var room = new Room
            {
                Community = community, CommunityId = community.Id,
                Name = "room", IsPublic = isPublicRoom
            };
            var message = new RoomMessage { Room = room, RoomId = room.Id, SenderId = actor.Id, Content = "hello" };
            var notification = new Notification
            {
                UserId = recipient.Id, ActorId = actor.Id,
                Type = "ROOM_MENTION", ReferenceType = "ROOM_MESSAGE", ReferenceId = message.Id
            };
            db.AddRange(owner, recipient, actor, community, member, room, message, notification);
            if (grant && !isPublicRoom)
                db.RoomMembers.Add(new RoomMember { Room = room, RoomId = room.Id, User = recipient, UserId = recipient.Id });
            await db.SaveChangesAsync();
            return new Fixture(db, recipient.Id, owner, recipient, actor, community, member, room, message, notification);
        }

        public async Task<Result> GetAsync(int page = 1, int pageSize = 20)
        {
            var response = Assert.IsType<OkObjectResult>(await Controller.Get(page, pageSize, default));
            var value = response.Value!;
            var itemObjects = ((IEnumerable)value.GetType().GetProperty("items")!.GetValue(value)!).Cast<object>();
            var ids = itemObjects.Select(x => (Guid)x.GetType().GetProperty("Id")!.GetValue(x)!).ToArray();
            var unread = (int)value.GetType().GetProperty("unreadCount")!.GetValue(value)!;
            var total = (int)value.GetType().GetProperty("totalCount")!.GetValue(value)!;
            return new Result(ids, unread, total);
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed record Result(Guid[] Ids, int UnreadCount, int TotalCount);

    private sealed class CurrentUser(Guid userId) : ICurrentUser
    {
        public Guid UserId { get; } = userId;
        public string? Email => null;
        public string? Username => null;
        public bool IsAuthenticated => true;
    }
}
