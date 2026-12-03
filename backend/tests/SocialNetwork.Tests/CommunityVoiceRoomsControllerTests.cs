using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Requests;
using SocialNetwork.Application.Content.Communities.Responses;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class CommunityVoiceRoomsControllerTests
{
    [Fact]
    public async Task TokenUsesStableCommunityRoomIdentityAndAuthenticatedUser()
    {
        var communityId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var roomId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var userId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var liveKit = new RecordingLiveKit();
        var controller = new CommunityVoiceRoomsController(
            new StubRoomService(new RoomResponse { Id = roomId, CommunityId = communityId, Type = "VOICE", Status = "ACTIVE" }),
            new StubCurrentUser(userId),
            liveKit);

        var result = await controller.GetToken(communityId, roomId, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal($"community-{communityId:N}-voice-{roomId:N}", liveKit.RoomName);
        Assert.Equal(userId, liveKit.UserId);
    }

    [Fact]
    public async Task TokenRejectsNonVoiceRoomBeforeCallingLiveKit()
    {
        var communityId = Guid.NewGuid();
        var roomId = Guid.NewGuid();
        var liveKit = new RecordingLiveKit();
        var controller = new CommunityVoiceRoomsController(
            new StubRoomService(new RoomResponse { Id = roomId, CommunityId = communityId, Type = "TEXT", Status = "ACTIVE" }),
            new StubCurrentUser(Guid.NewGuid()),
            liveKit);

        var result = await controller.GetToken(communityId, roomId, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null(liveKit.RoomName);
    }

    private sealed class RecordingLiveKit : ILiveKitProvider
    {
        public string? RoomName { get; private set; }
        public Guid UserId { get; private set; }
        public Task<object> CreateOrGetParticipantAccessAsync(string roomName, Guid userId, CancellationToken cancellationToken)
        {
            RoomName = roomName; UserId = userId;
            return Task.FromResult<object>(new { room = roomName });
        }
        public Task<object> CreateOrGetParticipantAccessAsync(SocialNetwork.Domain.Messaging.Entities.GroupCall call, Guid userId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<object> CreateOrGetParticipantAccessAsync(SocialNetwork.Domain.Messaging.Entities.PrivateCall call, Guid userId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task ClosePrivateCallRoomAsync(string roomName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> MuteUserAudioAndVerifyAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class StubCurrentUser(Guid userId) : ICurrentUser
    {
        public Guid UserId => userId;
        public string? Email => null;
        public string? Username => null;
        public bool IsAuthenticated => true;
    }

    private sealed class StubRoomService(RoomResponse room) : IRoomService
    {
        public Task<RoomResponse> GetRoomAsync(Guid currentUserId, Guid communityId, Guid roomId, CancellationToken cancellationToken = default) => Task.FromResult(room);
        public Task<IReadOnlyList<RoomResponse>> GetRoomsAsync(Guid currentUserId, Guid communityId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RoomResponse> CreateAsync(Guid currentUserId, Guid communityId, CreateRoomRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RoomResponse> UpdateAsync(Guid currentUserId, Guid communityId, Guid roomId, UpdateRoomRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RoomResponse> UpdateStatusAsync(Guid currentUserId, Guid communityId, Guid roomId, UpdateRoomStatusRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(Guid currentUserId, Guid communityId, Guid roomId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<RoomResponse>> ReorderAsync(Guid currentUserId, Guid communityId, ReorderRoomsRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
