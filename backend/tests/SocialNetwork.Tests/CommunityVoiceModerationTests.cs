using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Api.Services.Calls;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Authorization;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class CommunityVoiceModerationTests
{
    [Fact]
    public async Task MuteAndRemoveRequireTheirIndependentCommunityRolePermissions()
    {
        await using var fixture = await Fixture.CreateAsync(
            [CommunityPermissions.CallMuteMember],
            isPublicRoom: true);

        await fixture.Service.MuteMemberAsync(
            fixture.Community.Id,
            fixture.Room.Id,
            fixture.Moderator.Id,
            fixture.Target.Id,
            CancellationToken.None);

        Assert.True(fixture.LiveKit.IsMuted);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            fixture.Service.RemoveMemberAsync(
                fixture.Community.Id,
                fixture.Room.Id,
                fixture.Moderator.Id,
                fixture.Target.Id,
                CancellationToken.None));
        Assert.Equal(0, fixture.LiveKit.RemoveCount);
    }

    [Fact]
    public async Task MuteCanBeReversedAndKickLeavesRoomAccessAndVoiceLeaseUnchanged()
    {
        await using var fixture = await Fixture.CreateAsync(
            [
                CommunityPermissions.CallMuteMember,
                CommunityPermissions.CallRemoveMember
            ],
            isPublicRoom: true);

        await fixture.Service.MuteMemberAsync(
            fixture.Community.Id,
            fixture.Room.Id,
            fixture.Moderator.Id,
            fixture.Target.Id,
            CancellationToken.None);

        Assert.True(fixture.LiveKit.IsMuted);
        Assert.True(await fixture.LiveKit.SetParticipantAudioMutedAndVerifyAsync(
            fixture.Target.Id,
            fixture.Session.LiveKitRoomName,
            fixture.Session.ParticipantIdentity,
            muted: false,
            CancellationToken.None));
        Assert.False(fixture.LiveKit.IsMuted);

        await fixture.Service.RemoveMemberAsync(
            fixture.Community.Id,
            fixture.Room.Id,
            fixture.Moderator.Id,
            fixture.Target.Id,
            CancellationToken.None);

        var currentSession = await fixture.Db.VoiceSessions.SingleAsync(
            session => session.Id == fixture.Session.Id);
        var roomAccess = await fixture.Authorization.GetRoomAccessAsync(
            fixture.Room.Id,
            fixture.Target.Id);
        Assert.Equal("ACTIVE", currentSession.Status);
        Assert.True(roomAccess.CanView);
        Assert.Equal(1, fixture.LiveKit.RemoveCount);
    }

    [Fact]
    public async Task ModeratorWithoutPrivateRoomAccessCannotUseCommunityCallPermission()
    {
        await using var fixture = await Fixture.CreateAsync(
            [CommunityPermissions.CallMuteMember],
            isPublicRoom: false);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            fixture.Service.MuteMemberAsync(
                fixture.Community.Id,
                fixture.Room.Id,
                fixture.Moderator.Id,
                fixture.Target.Id,
                CancellationToken.None));
        Assert.False(fixture.LiveKit.IsMuted);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            AppDbContext db,
            Community community,
            User moderator,
            User target,
            Room room,
            VoiceSession session,
            CommunityAuthorizationService authorization,
            FakeLiveKit liveKit)
        {
            Db = db;
            Community = community;
            Moderator = moderator;
            Target = target;
            Room = room;
            Session = session;
            Authorization = authorization;
            LiveKit = liveKit;
            Service = new CommunityVoiceModerationService(db, authorization, liveKit);
        }

        public AppDbContext Db { get; }
        public Community Community { get; }
        public User Moderator { get; }
        public User Target { get; }
        public Room Room { get; }
        public VoiceSession Session { get; }
        public CommunityAuthorizationService Authorization { get; }
        public FakeLiveKit LiveKit { get; }
        public CommunityVoiceModerationService Service { get; }

        public static async Task<Fixture> CreateAsync(
            IReadOnlyCollection<string> permissionCodes,
            bool isPublicRoom)
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .Options);
            var owner = NewUser("owner");
            var moderator = NewUser("moderator");
            var target = NewUser("target");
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
                Name = "Moderator",
                Position = 1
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

            var moderatorMembership = CreateMembership(community, moderator, role);
            var targetMembership = CreateMembership(community, target, role);
            var room = new Room
            {
                Community = community,
                CommunityId = community.Id,
                Name = "voice",
                Type = RoomType.Voice,
                IsPublic = isPublicRoom
            };
            var session = new VoiceSession
            {
                UserId = target.Id,
                DeviceInstanceId = "target-device",
                SessionType = "COMMUNITY",
                ResourceId = room.Id,
                LiveKitRoomName = $"voice-{room.Id:N}",
                ParticipantIdentity = $"voice-target-{target.Id:N}",
                MicrophoneDesired = true,
                MicrophoneEffective = true,
                LeaseExpiresAt = DateTime.UtcNow.AddMinutes(1)
            };
            if (!isPublicRoom)
            {
                room.Members.Add(new RoomMember
                {
                    RoomId = room.Id,
                    UserId = target.Id
                });
            }

            db.AddRange(owner, moderator, target, community, role, room, session);
            db.CommunityMembers.AddRange(moderatorMembership, targetMembership);
            await db.SaveChangesAsync();

            var authorization = new CommunityAuthorizationService(db);
            var liveKit = new FakeLiveKit();
            return new Fixture(
                db,
                community,
                moderator,
                target,
                room,
                session,
                authorization,
                liveKit);
        }

        private static CommunityMember CreateMembership(
            Community community,
            User user,
            CommunityRole role)
        {
            var member = new CommunityMember
            {
                Community = community,
                CommunityId = community.Id,
                User = user,
                UserId = user.Id,
                Status = CommunityMemberStatus.Active
            };
            member.Roles.Add(new CommunityMemberRole
            {
                CommunityId = community.Id,
                UserId = user.Id,
                CommunityMember = member,
                Role = role
            });
            return member;
        }

        private static User NewUser(string name) => new()
        {
            Username = name,
            Email = $"{name}-{Guid.NewGuid():N}@test.invalid"
        };

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class FakeLiveKit : ILiveKitProvider
    {
        public bool IsMuted { get; private set; }
        public int RemoveCount { get; private set; }

        public Task<bool> SetParticipantAudioMutedAndVerifyAsync(
            Guid userId,
            string roomName,
            string participantIdentity,
            bool muted,
            CancellationToken cancellationToken)
        {
            IsMuted = muted;
            return Task.FromResult(true);
        }

        public Task<bool> RemoveParticipantAndVerifyAsync(
            Guid userId,
            string roomName,
            string participantIdentity,
            CancellationToken cancellationToken)
        {
            RemoveCount++;
            return Task.FromResult(true);
        }

        public Task<object> CreateOrGetParticipantAccessAsync(
            string roomName,
            Guid userId,
            string participantIdentity,
            Guid? callId,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task ClosePrivateCallRoomAsync(
            string roomName,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task<bool> MuteUserAudioAndVerifyAsync(
            Guid userId,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task<bool?> IsUserAudioUnmutedAndVerifyAsync(
            Guid userId,
            string roomName,
            string participantIdentity,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task<bool> MuteParticipantAudioAndVerifyAsync(
            Guid userId,
            string roomName,
            string participantIdentity,
            CancellationToken cancellationToken) => throw new NotImplementedException();
    }
}
