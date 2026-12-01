using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Api.Realtime;

public sealed class LiveKitProvider(IConfiguration config, IHttpClientFactory clients) : ILiveKitProvider
{
    public async Task<object> CreateOrGetParticipantAccessAsync(GroupCall call, Guid userId, CancellationToken ct)
    {
        var endpoint = config["LiveKit:Url"] ?? throw new InvalidOperationException("LiveKit:Url is not configured.");
        var key = config["LiveKit:ApiKey"] ?? throw new InvalidOperationException("LiveKit:ApiKey is not configured.");
        var secret = config["LiveKit:ApiSecret"] ?? throw new InvalidOperationException("LiveKit:ApiSecret is not configured.");
        var now = DateTimeOffset.UtcNow;
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256);
        var handler = new JwtSecurityTokenHandler();
        string Write(string subject, object grant, DateTime expiry) => handler.WriteToken(new JwtSecurityToken(key, "livekit",
            new[] { new Claim("sub", subject), new Claim("video", System.Text.Json.JsonSerializer.Serialize(grant)) }, now.UtcDateTime, expiry, credentials));
        var participantToken = Write(userId.ToString(), new { roomJoin = true, room = call.LiveKitRoomName, canPublish = true, canSubscribe = true, canPublishData = false, canUpdateOwnMetadata = false, canPublishSources = new[] { "MICROPHONE" } }, now.AddMinutes(15).UtcDateTime);
        var url = endpoint.Replace("ws://", "http://").Replace("wss://", "https://").TrimEnd('/');
        using var request = new HttpRequestMessage(HttpMethod.Post, url + "/twirp/livekit.RoomService/CreateRoom") { Content = JsonContent.Create(new { name = call.LiveKitRoomName, empty_timeout = 60 }) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Write("social-network-backend", new { roomCreate = true, room = call.LiveKitRoomName }, now.AddMinutes(1).UtcDateTime));
        using var response = await clients.CreateClient().SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!(response.StatusCode == System.Net.HttpStatusCode.Conflict || body.Contains("already exists", StringComparison.OrdinalIgnoreCase) || body.Contains("already_exists", StringComparison.OrdinalIgnoreCase))) response.EnsureSuccessStatusCode();
        }
        return new { callId = call.Id, room = call.LiveKitRoomName, liveKitUrl = endpoint, token = participantToken, tokenExpiresAt = now.AddMinutes(15) };
    }
}
