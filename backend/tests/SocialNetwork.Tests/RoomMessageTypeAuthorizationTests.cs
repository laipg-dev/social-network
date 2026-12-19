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
        Assert.Equal("member", sent.SenderName);
        Assert.Single(fixture.Db.RoomMessages);
        var createdEvent = Assert.Single(fixture.Realtime.Deliveries);
        Assert.Equal("MessageCreated", createdEvent.Event.EventType);
        Assert.Equal("member", createdEvent.Event.Payload["senderName"]);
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
    public async Task VisibleRoomMemberWithoutMessageSendCanReact()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: true);
        var access = await new CommunityAuthorizationService(fixture.Db)
            .GetRoomAccessAsync(fixture.Room.Id, fixture.Member.Id);
        var message = new RoomMessage
        {
            RoomId = fixture.Room.Id,
            SenderId = fixture.Member.Id,
            Content = "reactable"
        };
        fixture.Db.RoomMessages.Add(message);
        await fixture.Db.SaveChangesAsync();

        Assert.True(access.CanView);
        Assert.DoesNotContain(CommunityPermissions.MessageSend, access.Permissions);
        await fixture.Service.SetReactionAsync(fixture.Member.Id, message.Id, "LIKE", default);

        var reaction = await fixture.Db.RoomMessageReactions.SingleAsync();
        Assert.Equal(message.Id, reaction.MessageId);
        Assert.Equal(fixture.Member.Id, reaction.UserId);
        Assert.Equal("LIKE", reaction.Type);
    }

    [Fact]
    public async Task MemberWithoutRoomAccessCannotReact()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: false);
        var message = new RoomMessage
        {
            RoomId = fixture.Room.Id,
            SenderId = fixture.Member.Id,
            Content = "private"
        };
        fixture.Db.RoomMessages.Add(message);
        await fixture.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            fixture.Service.SetReactionAsync(fixture.Member.Id, message.Id, "LIKE", default));
        Assert.Empty(fixture.Db.RoomMessageReactions);
    }

    [Fact]
    public async Task LikeChangeAndUnlikeEnqueueReactionSnapshotsForRoomRecipients()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: true);
        var message = new RoomMessage
        {
            RoomId = fixture.Room.Id,
            SenderId = fixture.Member.Id,
            Content = "reactable"
        };
        fixture.Db.RoomMessages.Add(message);
        await fixture.Db.SaveChangesAsync();

        var observer = new User
        {
            Username = "observer",
            Email = $"observer-{Guid.NewGuid():N}@test.invalid"
        };
        var outsider = new User
        {
            Username = "outsider",
            Email = $"outsider-{Guid.NewGuid():N}@test.invalid"
        };
        var community = await fixture.Db.Communities.SingleAsync();
        fixture.Db.AddRange(observer, outsider, new CommunityMember
        {
            CommunityId = community.Id,
            UserId = observer.Id,
            Status = CommunityMemberStatus.Active
        });
        await fixture.Db.SaveChangesAsync();

        await fixture.Service.SetReactionAsync(fixture.Member.Id, message.Id, "LIKE", default);
        await fixture.Service.SetReactionAsync(fixture.Member.Id, message.Id, "HEART", default);
        await fixture.Service.SetReactionAsync(fixture.Member.Id, message.Id, null, default);
        await fixture.Service.SetReactionAsync(fixture.Member.Id, message.Id, null, default);

        var deliveries = fixture.Realtime.Deliveries;
        Assert.Equal(3, deliveries.Count);
        Assert.Equal(new[] { "LIKE", "HEART", null },
            deliveries.Select(delivery => delivery.Event.Payload["type"] as string));
        Assert.Equal(new Dictionary<string, int> { ["LIKE"] = 1 },
            Assert.IsType<Dictionary<string, int>>(deliveries[0].Event.Payload["reactions"]));
        Assert.Equal(new Dictionary<string, int> { ["HEART"] = 1 },
            Assert.IsType<Dictionary<string, int>>(deliveries[1].Event.Payload["reactions"]));
        Assert.Empty(Assert.IsType<Dictionary<string, int>>(deliveries[2].Event.Payload["reactions"]));

        foreach (var delivery in deliveries)
        {
            Assert.True(delivery.IsDurable);
            Assert.Equal("ReactionUpdated", delivery.Event.EventType);
            Assert.Equal("ROOM", delivery.Event.ScopeType);
            Assert.Equal(fixture.Room.Id.ToString(), delivery.Event.ScopeId);
            Assert.Equal(message.Id, delivery.Event.Payload["messageId"]);
            Assert.Equal(fixture.Member.Id, delivery.Event.Payload["userId"]);
            Assert.Contains(fixture.Member.Id, delivery.RecipientUserIds);
            Assert.Contains(observer.Id, delivery.RecipientUserIds);
            Assert.Contains(fixture.Owner.Id, delivery.RecipientUserIds);
            Assert.DoesNotContain(outsider.Id, delivery.RecipientUserIds);
            Assert.Matches(@"^\d+$", Assert.IsType<string>(delivery.Event.Payload["revision"]));
        }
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

    [Fact]
    public async Task RoomMentionsAndRepliesDoNotCreateMessageNotifications()
    {
        await using var fixture = await Fixture.CreateAsync(RoomType.Text, isPublic: true);
        var target = new User
        {
            Username = "mentioned",
            Email = $"mentioned-{Guid.NewGuid():N}@test.invalid"
        };
        var community = await fixture.Db.Communities.SingleAsync();
        var membership = new CommunityMember
        {
            CommunityId = community.Id,
            UserId = target.Id,
            Status = CommunityMemberStatus.Active
        };
        var parent = new RoomMessage
        {
            RoomId = fixture.Room.Id,
            SenderId = target.Id,
            Content = "original message"
        };
        fixture.Db.AddRange(target, membership, parent);
        await fixture.Db.SaveChangesAsync();

        var reply = await fixture.Service.CreateAsync(
            fixture.Member.Id,
            fixture.Room.Id,
            new("reply to @mentioned", parent.Id),
            [],
            default);

        Assert.Equal("member", reply.SenderName);
        Assert.Equal("mentioned", reply.ReplyToSenderName);
        Assert.Equal("original message", reply.ReplyToContent);
        Assert.Empty(fixture.Db.Notifications);
        Assert.DoesNotContain(fixture.Db.RealtimeOutboxMessages,
            item => item.EventType == "NotificationCreated");
        Assert.Equal("MessageCreated", Assert.Single(fixture.Realtime.Deliveries).Event.EventType);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(AppDbContext db, User owner, User member, Room room)
        {
            Db = db;
            Owner = owner;
            Member = member;
            Room = room;
            Storage = new TestStorage();
            Realtime = new TestRealtime();
            Service = new RoomMessageService(
                db,
                new CommunityAuthorizationService(db),
                Realtime,
                Storage);
        }

        public AppDbContext Db { get; }
        public User Owner { get; }
        public User Member { get; }
        public Room Room { get; }
        public TestStorage Storage { get; }
        public TestRealtime Realtime { get; }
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
            return new Fixture(db, owner, member, room);
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class TestRealtime : IRealtimeEventPublisher
    {
        public List<RealtimeDelivery> Deliveries { get; } = [];

        public Task PublishTransientAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task EnqueueDurableAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default)
        {
            Deliveries.Add(delivery);
            return Task.CompletedTask;
        }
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
