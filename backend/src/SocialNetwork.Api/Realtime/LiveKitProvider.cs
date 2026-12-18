using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using SocialNetwork.Domain.Messaging.Entities;

namespace SocialNetwork.Api.Realtime;

public sealed class LiveKitProvider(IConfiguration config, IHttpClientFactory clients) : ILiveKitProvider
{
    public async Task<bool> MuteUserAudioAndVerifyAsync(Guid userId, CancellationToken ct)
    {
        var identity = userId.ToString();
        var rooms = await TwirpAsync("livekit.RoomService/ListRooms", new { }, new { roomList = true }, ct);
        var roomsToVerify = new HashSet<string>(StringComparer.Ordinal);
        foreach (var room in rooms.RootElement.GetProperty("rooms").EnumerateArray())
        {
            var roomName = room.GetProperty("name").GetString();
            if (string.IsNullOrWhiteSpace(roomName)) continue;
            var participants = await TwirpAsync("livekit.RoomService/ListParticipants", new { room = roomName }, new { roomAdmin = true, room = roomName }, ct);
            foreach (var participant in participants.RootElement.GetProperty("participants").EnumerateArray())
            {
                if (!IsUserIdentity(participant, identity, userId)) continue;
                roomsToVerify.Add(roomName);
                if (!participant.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array) return false;
                foreach (var track in tracks.EnumerateArray())
                {
                    var source = track.TryGetProperty("source", out var src) ? src.GetString() : null;
                    var kind = track.TryGetProperty("type", out var typ) ? typ.GetString() : null;
                    if (!string.Equals(source, "MICROPHONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(kind, "AUDIO", StringComparison.OrdinalIgnoreCase)) continue;
                    var sid = track.TryGetProperty("sid", out var trackSid) ? trackSid.GetString() : null;
                    if (string.IsNullOrWhiteSpace(sid)) return false;
                    var participantIdentity = participant.GetProperty("identity").GetString();
                    if (string.IsNullOrWhiteSpace(participantIdentity)) return false;
                    if (!(track.TryGetProperty("muted", out var muted) && muted.ValueKind == JsonValueKind.True))
                        await TwirpAsync("livekit.RoomService/MutePublishedTrack", new { room = roomName, identity = participantIdentity, track_sid = sid, muted = true }, new { roomAdmin = true, room = roomName }, ct);
                }
            }
        }

        // A successful request is not proof. Re-read LiveKit's participant state and fail closed.
        foreach (var roomName in roomsToVerify)
        {
            var participants = await TwirpAsync("livekit.RoomService/ListParticipants", new { room = roomName }, new { roomAdmin = true, room = roomName }, ct);
            foreach (var participant in participants.RootElement.GetProperty("participants").EnumerateArray())
            {
                if (!IsUserIdentity(participant, identity, userId)) continue;
                if (!participant.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array) return false;
                foreach (var track in tracks.EnumerateArray())
                {
                    var source = track.TryGetProperty("source", out var src) ? src.GetString() : null;
                    var kind = track.TryGetProperty("type", out var typ) ? typ.GetString() : null;
                    if ((string.Equals(source, "MICROPHONE", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "AUDIO", StringComparison.OrdinalIgnoreCase))
                        && (!track.TryGetProperty("muted", out var muted) || muted.ValueKind != JsonValueKind.True)) return false;
                }
            }
        }
        return true;
    }

    public async Task<bool?> IsUserAudioUnmutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken ct)
    {
        var rooms = await TwirpAsync("livekit.RoomService/ListParticipants", new { room = roomName }, new { roomAdmin = true, room = roomName }, ct);
        foreach (var participant in rooms.RootElement.GetProperty("participants").EnumerateArray())
        {
            var identity = participant.TryGetProperty("identity", out var id) ? id.GetString() : null;
            if (!string.Equals(identity, participantIdentity, StringComparison.Ordinal)) continue;
            if (!IsUserIdentity(participant, userId.ToString(), userId)) return false;
            if (!participant.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array) return null;
            var audio = tracks.EnumerateArray().Where(track =>
            {
                var source = track.TryGetProperty("source", out var src) ? src.GetString() : null;
                var kind = track.TryGetProperty("type", out var typ) ? typ.GetString() : null;
                return string.Equals(source, "MICROPHONE", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "AUDIO", StringComparison.OrdinalIgnoreCase);
            }).ToArray();
            if (audio.Length == 0 || audio.Any(track => !track.TryGetProperty("muted", out _))) return null;
            return audio.Any(track => track.GetProperty("muted").ValueKind == JsonValueKind.False);
        }
        return null;
    }

    public async Task<bool> MuteParticipantAudioAndVerifyAsync(Guid userId, string roomName, string participantIdentity, CancellationToken ct)
        => await SetParticipantAudioMutedAndVerifyAsync(userId, roomName, participantIdentity, true, ct);

    public async Task<bool> SetParticipantAudioMutedAndVerifyAsync(Guid userId, string roomName, string participantIdentity, bool mutedState, CancellationToken ct)
    {
        async Task<JsonDocument> Participants() => await TwirpAsync("livekit.RoomService/ListParticipants", new { room = roomName }, new { roomAdmin = true, room = roomName }, ct);
        using var before = await Participants();
        var found = false;
        var changed = false;
        foreach (var participant in before.RootElement.GetProperty("participants").EnumerateArray())
        {
            var identity = participant.TryGetProperty("identity", out var id) ? id.GetString() : null;
            if (!string.Equals(identity, participantIdentity, StringComparison.Ordinal)) continue;
            if (!IsUserIdentity(participant, userId.ToString(), userId)) return false;
            found = true;
            if (!participant.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array) return false;
            foreach (var track in tracks.EnumerateArray())
            {
                var source = track.TryGetProperty("source", out var src) ? src.GetString() : null;
                var kind = track.TryGetProperty("type", out var typ) ? typ.GetString() : null;
                if (!string.Equals(source, "MICROPHONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(kind, "AUDIO", StringComparison.OrdinalIgnoreCase)) continue;
                if (!track.TryGetProperty("sid", out var sid) || string.IsNullOrWhiteSpace(sid.GetString())) return false;
                if (!track.TryGetProperty("muted", out var muted) || (muted.ValueKind == JsonValueKind.True) != mutedState)
                {
                    await TwirpAsync("livekit.RoomService/MutePublishedTrack", new { room = roomName, identity = participantIdentity, track_sid = sid.GetString(), muted = mutedState }, new { roomAdmin = true, room = roomName }, ct);
                    changed = true;
                }
            }
        }
        // A participant that has already left cannot publish audio. Treat this as
        // verified safe cleanup so disconnect/release ordering does not strand a lease.
        if (!found) return true;
        if (!changed) return true;
        using var after = await Participants();
        foreach (var participant in after.RootElement.GetProperty("participants").EnumerateArray())
        {
            var identity = participant.TryGetProperty("identity", out var id) ? id.GetString() : null;
            if (!string.Equals(identity, participantIdentity, StringComparison.Ordinal)) continue;
            if (!IsUserIdentity(participant, userId.ToString(), userId) || !participant.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array) return false;
            foreach (var track in tracks.EnumerateArray())
            {
                var source = track.TryGetProperty("source", out var src) ? src.GetString() : null;
                var kind = track.TryGetProperty("type", out var typ) ? typ.GetString() : null;
                if ((string.Equals(source, "MICROPHONE", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "AUDIO", StringComparison.OrdinalIgnoreCase))
                    && (!track.TryGetProperty("muted", out var actualMuted) || (actualMuted.ValueKind == JsonValueKind.True) != mutedState)) return false;
            }
            return true;
        }
        return true;
    }

    public async Task<bool> RemoveParticipantAndVerifyAsync(
        Guid userId,
        string roomName,
        string participantIdentity,
        CancellationToken ct)
    {
        async Task<JsonDocument> Participants() => await TwirpAsync(
            "livekit.RoomService/ListParticipants",
            new { room = roomName },
            new { roomAdmin = true, room = roomName },
            ct);

        using var before = await Participants();
        var participant = before.RootElement.GetProperty("participants")
            .EnumerateArray()
            .FirstOrDefault(item => string.Equals(
                item.TryGetProperty("identity", out var identity)
                    ? identity.GetString()
                    : null,
                participantIdentity,
                StringComparison.Ordinal));

        if (participant.ValueKind == JsonValueKind.Undefined)
        {
            return true;
        }

        if (!IsUserIdentity(participant, userId.ToString(), userId))
        {
            return false;
        }

        await TwirpAsync(
            "livekit.RoomService/RemoveParticipant",
            new { room = roomName, identity = participantIdentity },
            new { roomAdmin = true, room = roomName },
            ct);

        using var after = await Participants();
        return !after.RootElement.GetProperty("participants")
            .EnumerateArray()
            .Any(item => string.Equals(
                item.TryGetProperty("identity", out var identity)
                    ? identity.GetString()
                    : null,
                participantIdentity,
                StringComparison.Ordinal));
    }

    private static bool IsUserIdentity(JsonElement participant, string identity, Guid userId)
    {
        var value = participant.TryGetProperty("identity", out var id) ? id.GetString() : null;
        return value is not null && (string.Equals(value, identity, StringComparison.Ordinal)
            || value.EndsWith($"-{userId:N}", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<JsonDocument> TwirpAsync(string method, object body, object grant, CancellationToken ct)
    {
        var endpoint = config["LiveKit:Url"] ?? throw new InvalidOperationException("LiveKit:Url is not configured.");
        var key = config["LiveKit:ApiKey"] ?? throw new InvalidOperationException("LiveKit:ApiKey is not configured.");
        var secret = config["LiveKit:ApiSecret"] ?? throw new InvalidOperationException("LiveKit:ApiSecret is not configured.");
        var now = DateTimeOffset.UtcNow;
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(key, "livekit",
            new[] { new Claim("sub", "social-network-backend"), new Claim("video", JsonSerializer.Serialize(grant), Microsoft.IdentityModel.JsonWebTokens.JsonClaimValueTypes.Json) }, now.UtcDateTime, now.AddMinutes(1).UtcDateTime, credentials));
        var url = endpoint.Replace("ws://", "http://").Replace("wss://", "https://").TrimEnd('/');
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{url}/twirp/{method}") { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", jwt);
        using var response = await clients.CreateClient().SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    public async Task<object> CreateOrGetParticipantAccessAsync(string roomName, Guid userId, string participantIdentity, Guid? callId, CancellationToken ct)
    {
        var endpoint = config["LiveKit:Url"] ?? throw new InvalidOperationException("LiveKit:Url is not configured.");
        var key = config["LiveKit:ApiKey"] ?? throw new InvalidOperationException("LiveKit:ApiKey is not configured.");
        var secret = config["LiveKit:ApiSecret"] ?? throw new InvalidOperationException("LiveKit:ApiSecret is not configured.");
        var now = DateTimeOffset.UtcNow;
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256);
        var handler = new JwtSecurityTokenHandler();
        string Write(string subject, object grant, DateTime expiry) => handler.WriteToken(new JwtSecurityToken(key, "livekit",
            new[] { new Claim("sub", subject), new Claim("video", System.Text.Json.JsonSerializer.Serialize(grant), Microsoft.IdentityModel.JsonWebTokens.JsonClaimValueTypes.Json) }, now.UtcDateTime, expiry, credentials));
        var expiresAt = now.Add(callId.HasValue ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(15));
        var participantToken = Write(participantIdentity, new { roomJoin = true, room = roomName, canPublish = true, canSubscribe = true, canPublishData = false, canUpdateOwnMetadata = false, canPublishSources = new[] { "microphone" } }, expiresAt.UtcDateTime);
        var url = endpoint.Replace("ws://", "http://").Replace("wss://", "https://").TrimEnd('/');
        using var request = new HttpRequestMessage(HttpMethod.Post, url + "/twirp/livekit.RoomService/CreateRoom") { Content = JsonContent.Create(new { name = roomName, empty_timeout = 60 }) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Write("social-network-backend", new { roomCreate = true, room = roomName }, now.AddMinutes(1).UtcDateTime));
        using var response = await clients.CreateClient().SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!(response.StatusCode == System.Net.HttpStatusCode.Conflict || body.Contains("already exists", StringComparison.OrdinalIgnoreCase) || body.Contains("already_exists", StringComparison.OrdinalIgnoreCase))) response.EnsureSuccessStatusCode();
        }
        return callId.HasValue
            ? new { callId, room = roomName, liveKitUrl = endpoint, token = participantToken, tokenExpiresAt = expiresAt } as object
            : new { room = roomName, liveKitUrl = endpoint, token = participantToken, tokenExpiresAt = expiresAt };
    }

    public async Task ClosePrivateCallRoomAsync(string roomName, CancellationToken ct)
    {
        var endpoint = config["LiveKit:Url"] ?? throw new InvalidOperationException("LiveKit:Url is not configured.");
        var key = config["LiveKit:ApiKey"] ?? throw new InvalidOperationException("LiveKit:ApiKey is not configured.");
        var secret = config["LiveKit:ApiSecret"] ?? throw new InvalidOperationException("LiveKit:ApiSecret is not configured.");
        var now = DateTimeOffset.UtcNow;
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256);
        var grant = new { roomCreate = true, room = roomName };
        var jwt = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(key, "livekit",
            new[] { new Claim("sub", "social-network-backend"), new Claim("video", System.Text.Json.JsonSerializer.Serialize(grant), Microsoft.IdentityModel.JsonWebTokens.JsonClaimValueTypes.Json) }, now.UtcDateTime, now.AddMinutes(1).UtcDateTime, credentials));
        var url = endpoint.Replace("ws://", "http://").Replace("wss://", "https://").TrimEnd('/');
        using var request = new HttpRequestMessage(HttpMethod.Post, url + "/twirp/livekit.RoomService/DeleteRoom") { Content = JsonContent.Create(new { room = roomName }) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", jwt);
        using var response = await clients.CreateClient().SendAsync(request, ct);
        if (response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.NotFound) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        if (body.Contains("not found", StringComparison.OrdinalIgnoreCase) || body.Contains("does not exist", StringComparison.OrdinalIgnoreCase)) return;
        response.EnsureSuccessStatusCode();
    }
}
