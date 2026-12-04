using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Domain.Messaging.Entities;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class LiveKitProviderTests
{
    [Fact]
    public async Task PrivateCallAccessIsBoundToCallRoomAndRejectsNonParticipants()
    {
        const string apiKey = "test-livekit-key";
        const string apiSecret = "test-livekit-secret-that-is-long-enough";
        var caller = Guid.NewGuid(); var callee = Guid.NewGuid();
        var call = new PrivateCall { Id = Guid.NewGuid(), CallerId = caller, CalleeId = callee, LiveKitRoomName = "private-call-room" };
        var factory = new StubHttpClientFactory();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LiveKit:Url"] = "ws://localhost:7880", ["LiveKit:ApiKey"] = apiKey, ["LiveKit:ApiSecret"] = apiSecret
        }).Build();
        var provider = new LiveKitProvider(configuration, factory);

        var result = await provider.CreateOrGetParticipantAccessAsync(call.LiveKitRoomName, callee, $"voice-device-{callee:N}", call.Id, CancellationToken.None);
        Assert.Equal(call.Id, result.GetType().GetProperty("callId")!.GetValue(result));
        Assert.Equal(call.LiveKitRoomName, result.GetType().GetProperty("room")!.GetValue(result));
        var tokenExpiresAt = (DateTimeOffset)result.GetType().GetProperty("tokenExpiresAt")!.GetValue(result)!;
        Assert.InRange(tokenExpiresAt, DateTimeOffset.UtcNow.AddSeconds(50), DateTimeOffset.UtcNow.AddSeconds(70));
        var token = (string)result.GetType().GetProperty("token")!.GetValue(result)!;
        using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(token.Split('.')[1]));
        Assert.Equal($"voice-device-{callee:N}", payload.RootElement.GetProperty("sub").GetString());
        Assert.Equal(call.LiveKitRoomName, payload.RootElement.GetProperty("video").GetProperty("room").GetString());
        Assert.Equal("microphone", payload.RootElement.GetProperty("video").GetProperty("canPublishSources")[0].GetString());

    }

    [Fact]
    public async Task ParticipantTokenHasValidatedSignatureAndJsonRoomGrant()
    {
        const string apiKey = "test-livekit-key";
        const string apiSecret = "test-livekit-secret-that-is-long-enough";
        var userId = Guid.NewGuid();
        const string roomName = "test-room";
        var factory = new StubHttpClientFactory();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LiveKit:Url"] = "ws://localhost:7880",
            ["LiveKit:ApiKey"] = apiKey,
            ["LiveKit:ApiSecret"] = apiSecret
        }).Build();
        var provider = new LiveKitProvider(configuration, factory);

        var result = await provider.CreateOrGetParticipantAccessAsync(roomName, userId, $"voice-device-{userId:N}", null, CancellationToken.None);
        var token = (string)result.GetType().GetProperty("token")!.GetValue(result)!;
        var expiresAt = (DateTimeOffset)result.GetType().GetProperty("tokenExpiresAt")!.GetValue(result)!;
        var validation = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(apiSecret)),
            ValidateIssuer = true,
            ValidIssuer = apiKey,
            ValidateAudience = true,
            ValidAudience = "livekit",
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(2)
        };
        var principal = new JwtSecurityTokenHandler().ValidateToken(token, validation, out var validatedToken);
        var jwt = Assert.IsType<JwtSecurityToken>(validatedToken);
        Assert.Equal(SecurityAlgorithms.HmacSha256, jwt.Header.Alg);
        Assert.Equal(apiKey, principal.FindFirst("iss")?.Value);
        Assert.Equal($"voice-device-{userId:N}", principal.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal.FindFirst("sub")?.Value);
        Assert.InRange(expiresAt, DateTimeOffset.UtcNow.AddMinutes(14), DateTimeOffset.UtcNow.AddMinutes(16));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(expiresAt.ToUnixTimeSeconds()).UtcDateTime, jwt.ValidTo);

        using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(token.Split('.')[1]));
        var video = payload.RootElement.GetProperty("video");
        Assert.Equal(JsonValueKind.Object, video.ValueKind);
        Assert.True(video.GetProperty("roomJoin").GetBoolean());
        Assert.Equal(roomName, video.GetProperty("room").GetString());
        Assert.True(video.GetProperty("canPublish").GetBoolean());
        Assert.True(video.GetProperty("canSubscribe").GetBoolean());
        Assert.False(video.GetProperty("canPublishData").GetBoolean());
        Assert.False(video.GetProperty("canUpdateOwnMetadata").GetBoolean());
        Assert.Equal("microphone", video.GetProperty("canPublishSources")[0].GetString());
    }

    [Fact]
    public async Task MuteVerificationReadsTrackStateAgainAfterServerMute()
    {
        var userId = Guid.NewGuid();
        var handler = new MutableTrackHandler(userId);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LiveKit:Url"] = "http://localhost:7880", ["LiveKit:ApiKey"] = "test-key", ["LiveKit:ApiSecret"] = "test-livekit-secret-that-is-long-enough"
        }).Build();
        var provider = new LiveKitProvider(config, new StubHttpClientFactory(handler));

        Assert.True(await provider.MuteUserAudioAndVerifyAsync(userId, CancellationToken.None));
        Assert.Equal(1, handler.MuteCount);
        Assert.Equal(2, handler.ParticipantReads);
        Assert.Equal($"community-device-{userId:N}", handler.MutedIdentity);
    }

    [Fact]
    public async Task ReleaseMuteVerificationAcceptsParticipantAlreadyDisconnected()
    {
        var userId = Guid.NewGuid();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LiveKit:Url"] = "http://localhost:7880", ["LiveKit:ApiKey"] = "test-key", ["LiveKit:ApiSecret"] = "test-livekit-secret-that-is-long-enough"
        }).Build();
        var provider = new LiveKitProvider(config, new StubHttpClientFactory(new EmptyParticipantHandler()));

        Assert.True(await provider.MuteParticipantAudioAndVerifyAsync(userId, "room", $"device-{userId:N}", CancellationToken.None));
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler? handler = null) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler ?? new StubHandler());
    }

    private sealed class MutableTrackHandler(Guid userId) : HttpMessageHandler
    {
        private bool muted;
        public int MuteCount { get; private set; }
        public int ParticipantReads { get; private set; }
        public string? MutedIdentity { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var method = request.RequestUri!.AbsolutePath.Split('/').Last();
            if (method == "ListRooms") return Json("{\"rooms\":[{\"name\":\"room-one\"}]}");
            if (method == "ListParticipants")
            {
                ParticipantReads++;
                return Json($"{{\"participants\":[{{\"identity\":\"community-device-{userId:N}\",\"tracks\":[{{\"source\":\"MICROPHONE\",\"type\":\"AUDIO\",\"sid\":\"track-one\",\"muted\":{muted.ToString().ToLowerInvariant()}}}]}}]}}");
            }
            if (method == "MutePublishedTrack") { MuteCount++; muted = true; MutedIdentity = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.GetProperty("identity").GetString(); return Json("{}"); }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private sealed class EmptyParticipantHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"participants\":[]}", System.Text.Encoding.UTF8, "application/json") });
    }
}
