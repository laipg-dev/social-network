using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Infrastructure.Authorization;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class AnnouncementRoomAuthorizationTests
{
    [Fact]
    public async Task AnnouncementRequiresExplicitMessageSendOverrideWithoutChangingRoomVisibility()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Announcement, isPublicRoom: true);

        var access = await fixture.Authorization.GetRoomAccessAsync(fixture.Room.Id, fixture.MemberUser.Id);
        Assert.True(access.CanView);
        Assert.DoesNotContain(CommunityPermissions.MessageSend, access.Permissions);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            fixture.Authorization.RequireRoomPermissionAsync(
                fixture.Room.Id,
                fixture.MemberUser.Id,
                CommunityPermissions.MessageSend));

        fixture.Room.IsPublic = false;
        await fixture.Db.SaveChangesAsync();
        access = await fixture.Authorization.GetRoomAccessAsync(fixture.Room.Id, fixture.MemberUser.Id);
        Assert.False(access.CanView);

        fixture.Db.RoomMembers.Add(new RoomMember
        {
            RoomId = fixture.Room.Id,
            UserId = fixture.MemberUser.Id
        });
        await fixture.Db.SaveChangesAsync();
        access = await fixture.Authorization.GetRoomAccessAsync(fixture.Room.Id, fixture.MemberUser.Id);
        Assert.True(access.CanView);
        Assert.DoesNotContain(CommunityPermissions.MessageSend, access.Permissions);

        fixture.Db.RoomRolePermissions.Add(new RoomRolePermission
        {
            RoomId = fixture.Room.Id,
            RoleId = fixture.Role.Id,
            PermissionId = fixture.MessageSendPermission.Id,
            IsAllowed = true
        });
        await fixture.Db.SaveChangesAsync();

        access = await fixture.Authorization.GetRoomAccessAsync(fixture.Room.Id, fixture.MemberUser.Id);
        Assert.True(access.CanView);
        Assert.Contains(CommunityPermissions.MessageSend, access.Permissions);
        await fixture.Authorization.RequireRoomPermissionAsync(
            fixture.Room.Id,
            fixture.MemberUser.Id,
            CommunityPermissions.MessageSend);
    }

    [Fact]
    public async Task TextRoomKeepsCommunityRoleMessageSendPermission()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublicRoom: true);

        var access = await fixture.Authorization.GetRoomAccessAsync(fixture.Room.Id, fixture.MemberUser.Id);

        Assert.True(access.CanView);
        Assert.Contains(CommunityPermissions.MessageSend, access.Permissions);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            AppDbContext db,
            User memberUser,
            Room room,
            CommunityRole role,
            Permission messageSendPermission)
        {
            Db = db;
            MemberUser = memberUser;
            Room = room;
            Role = role;
            MessageSendPermission = messageSendPermission;
            Authorization = new CommunityAuthorizationService(db);
        }

        public AppDbContext Db { get; }
        public User MemberUser { get; }
        public Room Room { get; }
        public CommunityRole Role { get; }
        public Permission MessageSendPermission { get; }
        public ICommunityAuthorization Authorization { get; }

        public static async Task<Fixture> CreateAsync(string roomType, bool isPublicRoom)
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .Options);
            var owner = new User { Username = "owner", Email = $"owner-{Guid.NewGuid():N}@test.invalid" };
            var memberUser = new User { Username = "member", Email = $"member-{Guid.NewGuid():N}@test.invalid" };
            var community = new Community
            {
                Owner = owner,
                OwnerId = owner.Id,
                Name = "community",
                Slug = Guid.NewGuid().ToString("N")
            };
            var membership = new CommunityMember
            {
                Community = community,
                CommunityId = community.Id,
                User = memberUser,
                UserId = memberUser.Id,
                Status = CommunityMemberStatus.Active
            };
            var role = new CommunityRole
            {
                Community = community,
                CommunityId = community.Id,
                Name = "Member",
                Position = 0,
                IsDefault = true
            };
            var messageSendPermission = new Permission { Code = CommunityPermissions.MessageSend };
            role.Permissions.Add(new RolePermission
            {
                Role = role,
                Permission = messageSendPermission
            });
            membership.Roles.Add(new CommunityMemberRole
            {
                CommunityId = community.Id,
                UserId = memberUser.Id,
                CommunityMember = membership,
                Role = role
            });
            var room = new Room
            {
                Community = community,
                CommunityId = community.Id,
                Name = "announcements",
                Type = roomType,
                IsPublic = isPublicRoom
            };

            db.AddRange(owner, memberUser, community, membership, role, messageSendPermission, room);
            await db.SaveChangesAsync();
            return new Fixture(db, memberUser, room, role, messageSendPermission);
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
