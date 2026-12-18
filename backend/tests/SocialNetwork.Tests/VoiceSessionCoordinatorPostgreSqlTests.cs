using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Api.Services.Calls;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;
using Xunit;

namespace SocialNetwork.Tests;

[CollectionDefinition("Voice sessions PostgreSQL", DisableParallelization = true)]
public sealed class VoiceSessionsPostgreSqlCollection { }

internal sealed class VoiceSessionsPostgreSqlFactAttribute : FactAttribute
{
    public VoiceSessionsPostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION")))
            Skip = "Set G2_POSTGRES_TEST_CONNECTION to the dedicated disposable PostgreSQL database on port 55432.";
    }
}

[Collection("Voice sessions PostgreSQL")]
public sealed class VoiceSessionCoordinatorPostgreSqlTests
{
    private static string? Connection => Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION");

    [VoiceSessionsPostgreSqlFact]
    public async Task SerializesDuplicateDeviceRegistrationAndIssuesOnlyCoordinatorBoundGrants()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid(); var resourceId = await fixture.SeedVoiceRoomAsync();
        var liveKit = new RecordingLiveKit();
        var calls = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            await using var db = fixture.Context();
            return await new VoiceSessionTokenService(db, liveKit).RegisterAndIssueAsync(userId, "device-a", "COMMUNITY", resourceId,
                "community-voice-room", null, CancellationToken.None);
        }));

        var results = await Task.WhenAll(calls);
        Assert.All(results, Assert.NotNull);
        Assert.Equal(2, liveKit.TokenCount);
        await using var verify = fixture.Context();
        var sessions = await verify.VoiceSessions.Where(x => x.UserId == userId).ToListAsync();
        var session = Assert.Single(sessions);
        Assert.Equal(resourceId, session.ResourceId);
        Assert.Equal("device-a", session.DeviceInstanceId);
        Assert.Equal("community-voice-room", session.LiveKitRoomName);
        Assert.EndsWith($"-{userId:N}", session.ParticipantIdentity);
    }

    [VoiceSessionsPostgreSqlFact]
    public async Task DoesNotIssueTokenOrRegisterSessionWhenResourceIsUnauthorized()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid(); var liveKit = new RecordingLiveKit();
        await using var db = fixture.Context();
        var result = await new VoiceSessionTokenService(db, liveKit).RegisterAndIssueAsync(userId, "device-b", "PRIVATE", Guid.NewGuid(),
            "private-call-room", Guid.NewGuid(), CancellationToken.None);
        Assert.Null(result.Access);
        Assert.Equal("VOICE_SESSION_RESOURCE_UNAVAILABLE", result.FailureCode);
        Assert.Equal(0, liveKit.TokenCount);
        Assert.Equal(0, await db.VoiceSessions.CountAsync(x => x.UserId == userId));
    }

    [VoiceSessionsPostgreSqlFact]
    public async Task ReleaseIsIdempotentAndIgnoresAnOlderConnectionVersion()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid();
        var session = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = "device-release", SessionType = "COMMUNITY", ResourceId = Guid.NewGuid(),
            LiveKitRoomName = "room-release", ParticipantIdentity = $"participant-{userId:N}", Status = "ACTIVE",
            Version = 5, LeaseExpiresAt = DateTime.UtcNow.AddSeconds(30), LastHeartbeatAt = DateTime.UtcNow,
        };
        await using (var setup = fixture.Context()) { setup.VoiceSessions.Add(session); await setup.SaveChangesAsync(); }

        // Simulate rejoin: the same persisted row now represents a newer connection.
        await using (var rejoin = fixture.Context())
        {
            var current = await rejoin.VoiceSessions.SingleAsync(x => x.Id == session.Id);
            current.Version++;
            await rejoin.SaveChangesAsync();
        }
        var liveKit = new RecordingLiveKit();
        await using (var staleDb = fixture.Context())
        {
            var result = await Release(staleDb, userId, session.Id, 5, liveKit);
            Assert.IsType<NoContentResult>(result);
        }
        await using (var verify = fixture.Context())
            Assert.Equal("ACTIVE", (await verify.VoiceSessions.SingleAsync(x => x.Id == session.Id)).Status);
        Assert.Equal(0, liveKit.MuteCount);

        await using (var releaseDb = fixture.Context())
            Assert.IsType<NoContentResult>(await Release(releaseDb, userId, session.Id, 6, liveKit));
        await using (var retryDb = fixture.Context())
            Assert.IsType<NoContentResult>(await Release(retryDb, userId, session.Id, 6, liveKit));
        await using (var verify = fixture.Context())
        {
            var released = await verify.VoiceSessions.SingleAsync(x => x.Id == session.Id);
            Assert.Equal("RELEASED", released.Status);
            Assert.Equal(7, released.Version);
            Assert.Equal(released.LeaseExpiresAt, released.UpdatedAt);
        }
        Assert.Equal(1, liveKit.MuteCount);
    }

    [VoiceSessionsPostgreSqlFact]
    public async Task ReleaseAndRejoinSerializeAndLeaveTheNewSessionActive()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid();
        const string deviceId = "device-race";
        var roomId = await fixture.SeedVoiceRoomAsync();
        var session = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = deviceId, SessionType = "COMMUNITY", ResourceId = roomId,
            LiveKitRoomName = "room-race", ParticipantIdentity = $"participant-{userId:N}", Status = "ACTIVE",
            Version = 3, LeaseExpiresAt = DateTime.UtcNow.AddSeconds(30), LastHeartbeatAt = DateTime.UtcNow,
        };
        await using (var setup = fixture.Context()) { setup.VoiceSessions.Add(session); await setup.SaveChangesAsync(); }

        var muteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowMuteToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liveKit = new RecordingLiveKit(muteEntered, allowMuteToFinish.Task);
        await using var releaseDb = fixture.Context();
        var releaseTask = Release(releaseDb, userId, session.Id, 3, liveKit, deviceId);
        await muteEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var rejoinTask = Task.Run(async () =>
        {
            await using var rejoinDb = fixture.Context();
            return await new VoiceSessionTokenService(rejoinDb, liveKit).RegisterAndIssueAsync(userId, deviceId, "COMMUNITY", roomId,
                "room-race", null, CancellationToken.None);
        });
        await fixture.WaitForAdvisoryLockWaitAsync();
        allowMuteToFinish.SetResult();
        Assert.IsType<NoContentResult>(await releaseTask);
        var rejoin = await rejoinTask;
        Assert.NotNull(rejoin.Access);
        await using var verify = fixture.Context();
        var current = await verify.VoiceSessions.SingleAsync(x => x.Id == session.Id);
        Assert.Equal("ACTIVE", current.Status);
        Assert.Equal(5, current.Version);
        Assert.True(current.LeaseExpiresAt > DateTime.UtcNow.AddSeconds(20));
    }

    [VoiceSessionsPostgreSqlFact]
    public async Task MicrophoneReservationRejectsAStaleVersion()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid();
        var session = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = "device-version", SessionType = "COMMUNITY", ResourceId = Guid.NewGuid(),
            LiveKitRoomName = "room-version", ParticipantIdentity = $"participant-{userId:N}", Status = "ACTIVE",
            Version = 1, LeaseExpiresAt = DateTime.UtcNow.AddSeconds(30), LastHeartbeatAt = DateTime.UtcNow,
        };
        await using (var setup = fixture.Context()) { setup.VoiceSessions.Add(session); await setup.SaveChangesAsync(); }

        await using (var currentDb = fixture.Context())
            Assert.IsType<OkObjectResult>(await Microphone(currentDb, userId, session.Id, 1, reserveOnly: true));
        await using (var staleDb = fixture.Context())
            Assert.IsType<ConflictObjectResult>(await Microphone(staleDb, userId, session.Id, 1, reserveOnly: true));
        await using var verify = fixture.Context();
        var current = await verify.VoiceSessions.SingleAsync(x => x.Id == session.Id);
        Assert.Equal(2, current.Version);
        Assert.True(current.MicrophoneDesired);
        Assert.False(current.MicrophoneEffective);
    }

    [VoiceSessionsPostgreSqlFact]
    public async Task LateMuteForReleasedSessionIsIdempotentAfterLiveKitVerification()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid();
        var session = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = "device-late-mute", SessionType = "COMMUNITY", ResourceId = Guid.NewGuid(),
            LiveKitRoomName = "room-late-mute", ParticipantIdentity = $"participant-{userId:N}", Status = "RELEASED",
            Version = 4, LeaseExpiresAt = DateTime.UtcNow, LastHeartbeatAt = DateTime.UtcNow,
        };
        await using (var setup = fixture.Context()) { setup.VoiceSessions.Add(session); await setup.SaveChangesAsync(); }

        await using var db = fixture.Context();
        var response = await Microphone(db, userId, session.Id, 3, "device-late-mute", enabled: false);
        Assert.IsType<OkObjectResult>(response);
    }

    [VoiceSessionsPostgreSqlFact]
    public async Task ConcurrentMicrophoneTransitionsForOneSessionUseTheCurrentVersion()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid();
        var session = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = "device-same", SessionType = "COMMUNITY", ResourceId = Guid.NewGuid(),
            LiveKitRoomName = "room-same", ParticipantIdentity = $"participant-{userId:N}", Status = "ACTIVE",
            Version = 1, LeaseExpiresAt = DateTime.UtcNow.AddSeconds(30), LastHeartbeatAt = DateTime.UtcNow,
        };
        await using (var setup = fixture.Context()) { setup.VoiceSessions.Add(session); await setup.SaveChangesAsync(); }

        var unmuteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowUnmuteToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liveKit = new RecordingLiveKit(unmuteEntered: unmuteEntered, unmuteGate: allowUnmuteToFinish.Task);
        var firstTask = Task.Run(async () => { await using var db = fixture.Context(); return await Microphone(db, userId, session.Id, 1, "device-same", liveKit); });
        await unmuteEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var staleTask = Task.Run(async () => { await using var db = fixture.Context(); return await Microphone(db, userId, session.Id, 1, "device-same", liveKit); });
        await fixture.WaitForAdvisoryLockWaitAsync();
        allowUnmuteToFinish.SetResult();
        Assert.IsType<OkObjectResult>(await firstTask);
        Assert.IsType<ConflictObjectResult>(await staleTask);
        await using var verify = fixture.Context();
        Assert.Equal(2, (await verify.VoiceSessions.SingleAsync(x => x.Id == session.Id)).Version);
    }

    [VoiceSessionsPostgreSqlFact]
    public async Task DifferentDevicesAndVoiceTypesCannotEnableMicrophoneConcurrently()
    {
        await using var fixture = await Fixture.CreateAsync(Connection!);
        var userId = Guid.NewGuid();
        var community = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = "device-community", SessionType = "COMMUNITY", ResourceId = Guid.NewGuid(),
            LiveKitRoomName = "room-community", ParticipantIdentity = $"community-{userId:N}", Status = "ACTIVE",
            Version = 1, LeaseExpiresAt = DateTime.UtcNow.AddSeconds(30), LastHeartbeatAt = DateTime.UtcNow,
        };
        var group = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = "device-group", SessionType = "GROUP", ResourceId = Guid.NewGuid(),
            LiveKitRoomName = "room-group", ParticipantIdentity = $"group-{userId:N}", Status = "ACTIVE",
            Version = 1, LeaseExpiresAt = DateTime.UtcNow.AddSeconds(30), LastHeartbeatAt = DateTime.UtcNow,
        };
        var privateCall = new VoiceSession
        {
            UserId = userId, DeviceInstanceId = "device-private", SessionType = "PRIVATE", ResourceId = Guid.NewGuid(),
            LiveKitRoomName = "room-private", ParticipantIdentity = $"private-{userId:N}", Status = "ACTIVE",
            Version = 1, LeaseExpiresAt = DateTime.UtcNow.AddSeconds(30), LastHeartbeatAt = DateTime.UtcNow,
        };
        await using (var setup = fixture.Context()) { setup.VoiceSessions.AddRange(community, group, privateCall); await setup.SaveChangesAsync(); }

        var results = await Task.WhenAll(
            Task.Run(async () => { await using var db = fixture.Context(); return await Microphone(db, userId, community.Id, 1, community.DeviceInstanceId); }),
            Task.Run(async () => { await using var db = fixture.Context(); return await Microphone(db, userId, group.Id, 1, group.DeviceInstanceId); }),
            Task.Run(async () => { await using var db = fixture.Context(); return await Microphone(db, userId, privateCall.Id, 1, privateCall.DeviceInstanceId); }));
        Assert.Single(results.OfType<OkObjectResult>());
        Assert.Equal(2, results.OfType<ConflictObjectResult>().Count());
        await using var verify = fixture.Context();
        Assert.Equal(1, await verify.VoiceSessions.CountAsync(x => x.UserId == userId && x.MicrophoneEffective));
    }

    private static async Task<IActionResult> Release(AppDbContext db, Guid userId, Guid sessionId, long version, RecordingLiveKit liveKit, string deviceId = "device-release")
    {
        var service = new VoiceSessionService(db, liveKit, null!);
        var controller = new VoiceSessionsController(service, new TestCurrentUser(userId));
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Voice-Device-Id"] = deviceId;
        controller.ControllerContext = new ControllerContext { HttpContext = context };
        return await controller.Release(sessionId, new VoiceSessionsController.ReleaseRequest(version), CancellationToken.None);
    }

    private static async Task<IActionResult> Microphone(AppDbContext db, Guid userId, Guid sessionId, long version,
        string deviceId = "device-version", RecordingLiveKit? liveKit = null, bool reserveOnly = false, bool enabled = true)
    {
        var service = new VoiceSessionService(db, liveKit ?? new RecordingLiveKit(), null!);
        var controller = new VoiceSessionsController(service, new TestCurrentUser(userId));
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Voice-Device-Id"] = deviceId;
        controller.ControllerContext = new ControllerContext { HttpContext = context };
        return await controller.Microphone(sessionId, new VoiceSessionsController.TransitionRequest(enabled, version, ReserveOnly: reserveOnly), CancellationToken.None);
    }

    private sealed class Fixture(string connection) : IAsyncDisposable
    {
        public static async Task<Fixture> CreateAsync(string connection)
        {
            var parsed = new NpgsqlConnectionStringBuilder(connection);
            if (parsed.Port != 55432 || parsed.Database != "social_network_m4_test")
                throw new InvalidOperationException("Voice session tests only permit the dedicated social_network_m4_test database on port 55432.");
            var fixture = new Fixture(connection);
            await using var db = fixture.Context();
            await db.Database.MigrateAsync();
            return fixture;
        }

        public AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(
            new NpgsqlConnectionStringBuilder(connection) { ApplicationName = $"voice-session-test-{Guid.NewGuid():N}", Pooling = false }.ConnectionString).Options);
        public async Task WaitForAdvisoryLockWaitAsync()
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                await using var databaseConnection = new NpgsqlConnection(connection);
                await databaseConnection.OpenAsync();
                await using var command = new NpgsqlCommand("SELECT COUNT(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted", databaseConnection);
                if ((long)(await command.ExecuteScalarAsync())! > 0) return;
                await Task.Delay(25);
            }
            throw new TimeoutException("No request was observed waiting on a PostgreSQL advisory lock.");
        }
        public async Task<Guid> SeedVoiceRoomAsync()
        {
            var owner = new User { Email = $"{Guid.NewGuid():N}@voice-test.local", Username = $"u{Guid.NewGuid():N}"[..20], PasswordHash = "test" };
            var community = new Community { Owner = owner, OwnerId = owner.Id, Name = "Voice test", Slug = Guid.NewGuid().ToString("N") };
            var room = new Room { Community = community, CommunityId = community.Id, Name = "Voice test room", Type = RoomType.Voice };
            await using var db = Context();
            db.Users.Add(owner); db.Communities.Add(community); db.Rooms.Add(room);
            await db.SaveChangesAsync();
            return room.Id;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingLiveKit(TaskCompletionSource? muteEntered = null, Task? muteGate = null,
        TaskCompletionSource? unmuteEntered = null, Task? unmuteGate = null) : ILiveKitProvider
    {
        private int tokenCount;
        private int muteCount;
        public int TokenCount => tokenCount;
        public int MuteCount => muteCount;
        public bool MuteVerified { get; init; } = true;
        public Task<bool> MuteUserAudioAndVerifyAsync(Guid userId, CancellationToken ct) => Task.FromResult(MuteVerified);
        public async Task<bool?> IsUserAudioUnmutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken ct)
        {
            unmuteEntered?.TrySetResult();
            if (unmuteGate is not null) await unmuteGate.WaitAsync(ct);
            return true;
        }
        public async Task<bool> MuteParticipantAudioAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken ct)
        {
            Interlocked.Increment(ref muteCount);
            muteEntered?.TrySetResult();
            if (muteGate is not null) await muteGate.WaitAsync(ct);
            return true;
        }
        public Task<bool> SetParticipantAudioMutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, bool muted, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> RemoveParticipantAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken ct) => Task.FromResult(true);
        public Task<object> CreateOrGetParticipantAccessAsync(string roomName, Guid userId, string participantIdentity, Guid? callId, CancellationToken ct)
        {
            Interlocked.Increment(ref tokenCount);
            return Task.FromResult<object>(new { callId, room = roomName, liveKitUrl = "ws://test", token = "mic-grant", tokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(1) });
        }
        public Task ClosePrivateCallRoomAsync(string roomName, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class TestCurrentUser(Guid userId) : ICurrentUser
    {
        public Guid UserId => userId;
        public string? Email => null;
        public string? Username => null;
        public bool IsAuthenticated => true;
    }
}
