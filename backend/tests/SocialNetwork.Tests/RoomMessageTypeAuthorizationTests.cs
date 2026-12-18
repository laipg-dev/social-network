using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Application.Content.Communities;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Authorization;
using SocialNetwork.Infrastructure.Messaging;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class RoomMessageTypeAuthorizationTests
{
    [Fact]
    public async Task TextPublicRoomDoesNotRequireMessageSend()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: true);

        var sent = await fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("hello"),
            [],
            default);

        Assert.Equal("hello", sent.Content);
        Assert.Single(fixture.Db.RoomMessages);
    }

    [Fact]
    public async Task TextPrivateRoomWithRoomAccessDoesNotRequireMessageSend()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: false, grantPrivateAccess: true);

        var sent = await fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("private hello"),
            [],
            default);

        Assert.Equal("private hello", sent.Content);
        Assert.Single(fixture.Db.RoomMessages);
    }

    [Fact]
    public async Task TextPrivateRoomWithoutRoomAccessIsRejected()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: false);

        await Assert.ThrowsAsync<NotFoundException>(() => fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("private hello"),
            [],
            default));
        Assert.Empty(fixture.Db.RoomMessages);
    }

    [Fact]
    public async Task TextRoomImageUploadDoesNotRequireMessageSend()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: true);
        var image = new RoomMessageImage(
            new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10, 0]),
            "photo.png");

        var sent = await fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new(null),
            [image],
            default);

        Assert.Single(sent.AttachmentIds);
        Assert.Equal(1, fixture.Storage.UploadCount);
    }

    [Fact]
    public async Task AnnouncementRoomAllowsExplicitRoomMessageSendAllow()
    {
        await using var fixture = await Fixture.CreateAsync(
            RoomType.Announcement,
            isPublic: true,
            roomMessageSendAllow: true);

        var sent = await fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("announcement"),
            [],
            default);

        Assert.Equal("announcement", sent.Content);
    }

    [Fact]
    public async Task AnnouncementRoomDoesNotInheritCommunityMessageSend()
    {
        await using var fixture = await Fixture.CreateAsync(
            RoomType.Announcement,
            isPublic: true,
            communityMessageSend: true);

        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("announcement"),
            [],
            default));
        Assert.Empty(fixture.Db.RoomMessages);
    }

    [Fact]
    public async Task AnnouncementRoomWithoutMessageSendIsRejected()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Announcement, isPublic: true);

        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("announcement"),
            [],
            default));
        Assert.Empty(fixture.Db.RoomMessages);
    }

    [Fact]
    public async Task AnnouncementRoomDenyOverridesCommunityMessageSend()
    {
        await using var fixture = await Fixture.CreateAsync(
            RoomType.Announcement,
            isPublic: true,
            communityMessageSend: true,
            roomMessageSendAllow: false);

        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("announcement"),
            [],
            default));
        Assert.Empty(fixture.Db.RoomMessages);
    }

    [Fact]
    public async Task VoiceRoomDoesNotAcceptRoomMessages()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Voice, isPublic: true);

        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("voice message"),
            [],
            default));
        Assert.Empty(fixture.Db.RoomMessages);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(AppDbContext db, User member, Room room)
        {
            Db = db;
            Member = member;
            Room = room;
            Storage = new TestStorage();
            Service = new RoomMessageService(
                db,
                new CommunityAuthorizationService(db),
                new TestRealtime(),
                Storage);
        }

        public AppDbContext Db { get; }
        public User Member { get; }
        public Room Room { get; }
        public TestStorage Storage { get; }
        public RoomMessageService Service { get; }

        public static async Task<Fixture> CreateAsync(
            string roomType,
            bool isPublic,
            bool grantPrivateAccess = false,
            bool communityMessageSend = false,
            bool? roomMessageSendAllow = null)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var db = new AppDbContext(options);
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
            var role = new CommunityRole
            {
                Community = community,
                CommunityId = community.Id,
                Name = "Member",
                Position = 0
            };
            var membership = new CommunityMember
            {
                Community = community,
                CommunityId = community.Id,
                User = member,
                UserId = member.Id,
                Status = CommunityMemberStatus.Active
            };
            membership.Roles.Add(new CommunityMemberRole
            {
                CommunityId = community.Id,
                UserId = member.Id,
                RoleId = role.Id,
                CommunityMember = membership,
                Role = role
            });
            var room = new Room
            {
                Community = community,
                CommunityId = community.Id,
                Name = "room",
                Type = roomType,
                IsPublic = isPublic
            };
            db.AddRange(owner, member, community, role, membership, room);

            if (communityMessageSend || roomMessageSendAllow.HasValue)
            {
                var permission = new Permission { Code = CommunityPermissions.MessageSend };
                db.Permissions.Add(permission);
                if (communityMessageSend)
                {
                    role.Permissions.Add(new RolePermission
                    {
                        Role = role,
                        RoleId = role.Id,
                        Permission = permission,
                        PermissionId = permission.Id
                    });
                }

                if (roomMessageSendAllow.HasValue)
                {
                    db.RoomRolePermissions.Add(new RoomRolePermission
                    {
                        Room = room,
                        RoomId = room.Id,
                        Role = role,
                        RoleId = role.Id,
                        Permission = permission,
                        PermissionId = permission.Id,
                        IsAllowed = roomMessageSendAllow.Value
                    });
                }
            }

            if (grantPrivateAccess)
            {
                db.RoomMembers.Add(new RoomMember
                {
                    Room = room,
                    RoomId = room.Id,
                    User = member,
                    UserId = member.Id
                });
            }

            await db.SaveChangesAsync();
            return new Fixture(db, member, room);
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class TestRealtime : IRealtimeEventPublisher
    {
        public Task PublishTransientAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task EnqueueDurableAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class TestStorage : IStorageService
    {
        public int UploadCount { get; private set; }

        public Task<StoredFile> UploadAsync(
            FileUploadRequest file,
            string category,
            CancellationToken cancellationToken = default)
        {
            UploadCount++;
            return Task.FromResult(new StoredFile($"test/{UploadCount}"));
        }

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<StorageObjectMetadata?> GetMetadataAsync(
            string storageKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<StorageObjectMetadata?>(null);

        public Task<SignedStorageUrl> CreateSignedUrlAsync(
            string storageKey,
            Uri requestBaseUri,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SignedStorageUrl("/signed", DateTime.UtcNow.AddMinutes(15)));

        public Task<Stream> OpenSignedReadAsync(
            string storageKey,
            long expiresAt,
            string signature,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(Stream.Null);
    }
}
