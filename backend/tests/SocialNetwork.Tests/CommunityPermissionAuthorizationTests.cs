using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Infrastructure.Authorization;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class CommunityPermissionAuthorizationTests
{
    [Fact]
    public async Task LegacyRoomEditGrantsOnlyRoomEditing()
    {
        await using var fixture = await Fixture.CreateAsync(
            [CommunityPermissions.RoomEdit],
            isPublicRoom: true);

        var access = await fixture.Authorization.GetRoomAccessAsync(
            fixture.Room.Id,
            fixture.Member.Id);

        Assert.True(access.CanView);
        Assert.Contains(CommunityPermissions.RoomEdit, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomManage, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomDelete, access.Permissions);
        await fixture.Authorization.RequireRoomPermissionAsync(
            fixture.Room.Id,
            fixture.Member.Id,
            CommunityPermissions.RoomEdit);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            fixture.Authorization.RequireRoomPermissionAsync(
                fixture.Room.Id,
                fixture.Member.Id,
                CommunityPermissions.RoomDelete));
    }

    [Fact]
    public async Task LegacyRoomDeleteGrantsOnlyRoomDeletion()
    {
        await using var fixture = await Fixture.CreateAsync(
            [CommunityPermissions.RoomDelete],
            isPublicRoom: true);

        var access = await fixture.Authorization.GetRoomAccessAsync(
            fixture.Room.Id,
            fixture.Member.Id);

        Assert.Contains(CommunityPermissions.RoomDelete, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomManage, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomEdit, access.Permissions);
        await fixture.Authorization.RequireRoomPermissionAsync(
            fixture.Room.Id,
            fixture.Member.Id,
            CommunityPermissions.RoomDelete);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            fixture.Authorization.RequireRoomPermissionAsync(
                fixture.Room.Id,
                fixture.Member.Id,
                CommunityPermissions.RoomEdit));
    }

    [Fact]
    public async Task RoomAccessManagementDoesNotGrantMessageSend()
    {
        await using var fixture = await Fixture.CreateAsync(
            [CommunityPermissions.RoomAccessManage],
            isPublicRoom: true);

        var access = await fixture.Authorization.GetRoomAccessAsync(
            fixture.Room.Id,
            fixture.Member.Id);

        Assert.Contains(CommunityPermissions.RoomMemberManage, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomAccessManage, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.MessageSend, access.Permissions);
    }

    [Fact]
    public async Task RoomMemberViewAndManageAreIndependent()
    {
        await using var viewer = await Fixture.CreateAsync(
            [CommunityPermissions.RoomMemberView],
            isPublicRoom: true);
        var viewAccess = await viewer.Authorization.GetAccessAsync(
            viewer.Community.Id,
            viewer.Member.Id);

        Assert.Contains(CommunityPermissions.RoomMemberView, viewAccess.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomMemberManage, viewAccess.Permissions);
        await viewer.Authorization.RequireCommunityPermissionAsync(
            viewer.Community.Id,
            viewer.Member.Id,
            CommunityPermissions.RoomMemberView);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            viewer.Authorization.RequireCommunityPermissionAsync(
                viewer.Community.Id,
                viewer.Member.Id,
                CommunityPermissions.RoomMemberManage));

        await using var manager = await Fixture.CreateAsync(
            [CommunityPermissions.RoomMemberManage],
            isPublicRoom: true);
        var manageAccess = await manager.Authorization.GetAccessAsync(
            manager.Community.Id,
            manager.Member.Id);

        Assert.Contains(CommunityPermissions.RoomMemberManage, manageAccess.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomMemberView, manageAccess.Permissions);
    }

    [Fact]
    public async Task CommunityRolePermissionsDoNotGrantAccessToPrivateRoom()
    {
        await using var fixture = await Fixture.CreateAsync(
            [
                CommunityPermissions.RoomManage,
                CommunityPermissions.RoomMemberManage,
                CommunityPermissions.MessageSend
            ],
            isPublicRoom: false);

        var access = await fixture.Authorization.GetRoomAccessAsync(
            fixture.Room.Id,
            fixture.Member.Id);

        Assert.False(access.CanView);
        Assert.False(await fixture.Authorization.CanViewRoomAsync(
            fixture.Room.Id,
            fixture.Member.Id));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            fixture.Authorization.RequireRoomPermissionAsync(
                fixture.Room.Id,
                fixture.Member.Id,
                CommunityPermissions.MessageSend));
    }

    [Fact]
    public async Task RoomManageGrantsRoomEditingAndDeletionButCommunityDeleteRemainsOwnerOnly()
    {
        await using var fixture = await Fixture.CreateAsync(
            [
                CommunityPermissions.RoomManage,
                CommunityPermissions.CommunityDelete
            ],
            isPublicRoom: true);

        var access = await fixture.Authorization.GetAccessAsync(
            fixture.Community.Id,
            fixture.Member.Id);

        Assert.Contains(CommunityPermissions.RoomManage, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomEdit, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.RoomDelete, access.Permissions);
        Assert.DoesNotContain(CommunityPermissions.CommunityDelete, access.Permissions);
        await fixture.Authorization.RequireRoomPermissionAsync(
            fixture.Room.Id,
            fixture.Member.Id,
            CommunityPermissions.RoomEdit);
        await fixture.Authorization.RequireRoomPermissionAsync(
            fixture.Room.Id,
            fixture.Member.Id,
            CommunityPermissions.RoomDelete);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            fixture.Authorization.RequireCommunityPermissionAsync(
                fixture.Community.Id,
                fixture.Member.Id,
                CommunityPermissions.CommunityDelete));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            AppDbContext db,
            Community community,
            User member,
            Room room)
        {
            Db = db;
            Community = community;
            Member = member;
            Room = room;
            Authorization = new CommunityAuthorizationService(db);
        }

        public AppDbContext Db { get; }
        public Community Community { get; }
        public User Member { get; }
        public Room Room { get; }
        public CommunityAuthorizationService Authorization { get; }

        public static async Task<Fixture> CreateAsync(
            IReadOnlyCollection<string> permissionCodes,
            bool isPublicRoom)
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .Options);
            var owner = new User
            {
                Username = "owner",
                Email = $"owner-{Guid.NewGuid():N}@test.invalid"
            };
            var member = new User
            {
                Username = "member",
                Email = $"member-{Guid.NewGuid():N}@test.invalid"
            };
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
                User = member,
                UserId = member.Id,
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
            foreach (var code in permissionCodes)
            {
                var permission = new Permission { Code = code };
                role.Permissions.Add(new RolePermission
                {
                    Role = role,
                    Permission = permission
                });
            }

            membership.Roles.Add(new CommunityMemberRole
            {
                CommunityId = community.Id,
                UserId = member.Id,
                CommunityMember = membership,
                Role = role
            });
            var room = new Room
            {
                Community = community,
                CommunityId = community.Id,
                Name = "room",
                IsPublic = isPublicRoom
            };

            db.AddRange(owner, member, community, membership, role, room);
            await db.SaveChangesAsync();
            return new Fixture(db, community, member, room);
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
