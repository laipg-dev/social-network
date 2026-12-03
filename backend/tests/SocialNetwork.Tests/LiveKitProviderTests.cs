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

        var result = await provider.CreateOrGetParticipantAccessAsync(call, callee, CancellationToken.None);
        Assert.Equal(call.Id, result.GetType().GetProperty("callId")!.GetValue(result));
        Assert.Equal(call.LiveKitRoomName, result.GetType().GetProperty("room")!.GetValue(result));
        var tokenExpiresAt = (DateTimeOffset)result.GetType().GetProperty("tokenExpiresAt")!.GetValue(result)!;
        Assert.InRange(tokenExpiresAt, DateTimeOffset.UtcNow.AddSeconds(50), DateTimeOffset.UtcNow.AddSeconds(70));
        var token = (string)result.GetType().GetProperty("token")!.GetValue(result)!;
        using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(token.Split('.')[1]));
        Assert.Equal($"call-{call.Id:N}-{callee:N}", payload.RootElement.GetProperty("sub").GetString());
        Assert.Equal(call.LiveKitRoomName, payload.RootElement.GetProperty("video").GetProperty("room").GetString());
        Assert.Equal("microphone", payload.RootElement.GetProperty("video").GetProperty("canPublishSources")[0].GetString());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => provider.CreateOrGetParticipantAccessAsync(call, Guid.NewGuid(), CancellationToken.None));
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

        var result = await provider.CreateOrGetParticipantAccessAsync(roomName, userId, CancellationToken.None);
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
        Assert.Equal(userId.ToString(), principal.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal.FindFirst("sub")?.Value);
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

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new StubHandler());
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
