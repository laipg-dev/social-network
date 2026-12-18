using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Api.Services.Calls;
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
        var coordinator = new RecordingCoordinator();
        var controller = new CommunityVoiceRoomsController(
            new StubRoomService(new RoomResponse { Id = roomId, CommunityId = communityId, Type = "VOICE", Status = "ACTIVE" }),
            new StubCurrentUser(userId),
            coordinator,
            new StubModerationService());
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.HttpContext.Request.Headers["X-Voice-Device-Id"] = "test-device";

        var result = await controller.GetToken(communityId, roomId, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal($"community-{communityId:N}-voice-{roomId:N}", coordinator.RoomName);
        Assert.Equal(userId, coordinator.UserId);
    }

    [Fact]
    public async Task TokenRejectsNonVoiceRoomBeforeCallingLiveKit()
    {
        var communityId = Guid.NewGuid();
        var roomId = Guid.NewGuid();
        var coordinator = new RecordingCoordinator();
        var controller = new CommunityVoiceRoomsController(
            new StubRoomService(new RoomResponse { Id = roomId, CommunityId = communityId, Type = "TEXT", Status = "ACTIVE" }),
            new StubCurrentUser(Guid.NewGuid()),
            coordinator,
            new StubModerationService());
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.HttpContext.Request.Headers["X-Voice-Device-Id"] = "test-device";

        var result = await controller.GetToken(communityId, roomId, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null(coordinator.RoomName);
    }

    [Fact]
    public async Task TokenReturnsNotFoundWhenResourceIsNoLongerAvailable()
    {
        var communityId = Guid.NewGuid();
        var roomId = Guid.NewGuid();
        var coordinator = new RecordingCoordinator { FailureCode = "VOICE_SESSION_RESOURCE_UNAVAILABLE" };
        var controller = new CommunityVoiceRoomsController(
            new StubRoomService(new RoomResponse { Id = roomId, CommunityId = communityId, Type = "VOICE", Status = "ACTIVE" }),
            new StubCurrentUser(Guid.NewGuid()),
            coordinator,
            new StubModerationService());
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.HttpContext.Request.Headers["X-Voice-Device-Id"] = "test-device";

        var result = await controller.GetToken(communityId, roomId, CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    private sealed class RecordingCoordinator : IVoiceSessionTokenService
    {
        public string? RoomName { get; private set; }
        public Guid UserId { get; private set; }
        public string? FailureCode { get; init; }
        public Task<VoiceSessionTokenResult> RegisterAndIssueAsync(Guid userId, string deviceId, string type, Guid resourceId, string room, Guid? callId, CancellationToken ct)
        {
            RoomName = room; UserId = userId;
            return Task.FromResult(FailureCode is null ? VoiceSessionTokenResult.Success(new { room }) : VoiceSessionTokenResult.Failure(FailureCode));
        }
    }

    private sealed class StubModerationService : ICommunityVoiceModerationService
    {
        public Task MuteMemberAsync(Guid communityId, Guid roomId, Guid moderatorUserId, Guid targetUserId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RemoveMemberAsync(Guid communityId, Guid roomId, Guid moderatorUserId, Guid targetUserId, CancellationToken cancellationToken) => Task.CompletedTask;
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
