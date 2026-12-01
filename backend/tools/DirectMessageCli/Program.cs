using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

const string DefaultUrl = "http://localhost:5201";
var baseUrl = args.FirstOrDefault(a => Uri.TryCreate(a, UriKind.Absolute, out _)) ?? DefaultUrl;
var trustLocalDevCert = args.Contains("--trust-local-dev-cert", StringComparer.OrdinalIgnoreCase);
if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https"))
{
    Console.Error.WriteLine("Use an http:// or https:// API base URL.");
    return;
}
if (trustLocalDevCert && (!baseUri.IsLoopback || baseUri.Scheme != "https"))
{
    Console.Error.WriteLine("--trust-local-dev-cert is restricted to HTTPS localhost URLs.");
    return;
}

Console.WriteLine($"Social Network direct messaging test client — {baseUri}");
Console.WriteLine("Enter an existing JWT, or type login to use POST /api/auth/login.");
Console.Write("Access token (hidden): ");
var credential = ReadSecret();
string token;
if (credential.Equals("login", StringComparison.OrdinalIgnoreCase))
{
    Console.Write("Email: "); var email = Console.ReadLine() ?? "";
    Console.Write("Password (hidden): "); var password = ReadSecret();
    using var loginHttp = CreateHttpClient(baseUri, trustLocalDevCert);
    using var response = await loginHttp.PostAsJsonAsync("api/auth/login", new { email, password });
    if (!response.IsSuccessStatusCode) { Console.WriteLine($"Login failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}"); return; }
    using var login = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    token = login.RootElement.GetProperty("accessToken").GetString()!;
    Console.WriteLine($"Authenticated as {login.RootElement.GetProperty("username").GetString()} ({login.RootElement.GetProperty("userId").GetGuid()}). Token was not displayed.");
}
else token = credential;
if (string.IsNullOrWhiteSpace(token)) { Console.WriteLine("A token is required."); return; }

using var http = CreateHttpClient(baseUri, trustLocalDevCert);
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
var hubUri = new Uri(baseUri, "/hubs/realtime");
var hub = new HubConnectionBuilder().WithUrl(hubUri, options =>
{
    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
    if (trustLocalDevCert) options.HttpMessageHandlerFactory = handler =>
    {
        if (handler is HttpClientHandler clientHandler)
            clientHandler.ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri?.IsLoopback == true;
        return handler;
    };
}).WithAutomaticReconnect().Build();

Guid? activeConversation = null;
var events = new[] { "DirectMessageCreated", "DirectMessageUpdated", "DirectMessageDeleted", "DirectReadStateUpdated" };
foreach (var eventName in events)
    hub.On<JsonElement>(eventName, payload => PrintEvent(eventName, payload));
hub.On<JsonElement>("AuthenticationRevoked", _ => Console.WriteLine("[SignalR] AuthenticationRevoked"));
hub.Reconnecting += error => { Console.WriteLine($"[SignalR] reconnecting: {error?.Message ?? "connection lost"}"); return Task.CompletedTask; };
hub.Reconnected += async id =>
{
    Console.WriteLine($"[SignalR] reconnected ({id})");
    if (activeConversation is Guid conversationId) await Subscribe(conversationId);
};
hub.Closed += error => { Console.WriteLine($"[SignalR] disconnected: {error?.Message ?? "closed"}"); return Task.CompletedTask; };
try { await hub.StartAsync(); Console.WriteLine("[SignalR] connected"); }
catch (Exception ex) { Console.WriteLine($"[SignalR] connection failed: {ex.Message}; REST commands remain available."); }

Console.WriteLine("Type help for commands.");
while (true)
{
    Console.Write("dm> "); var line = Console.ReadLine(); if (line is null) break;
    var split = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
    if (split.Length == 0) continue;
    var command = split[0].ToLowerInvariant(); var rest = split.Length > 1 ? split[1].Trim() : "";
    try
    {
        switch (command)
        {
            case "help":
                Console.WriteLine("me | conversations | create <otherUserId> | use <conversationId> | history [limit] [cursor] | send <text> | edit <messageId> <text> | delete <messageId> | read | status | exit");
                Console.WriteLine("create/use/history/send subscribes to DIRECT_CONVERSATION realtime events."); break;
            case "me": Show(await Get("api/profile")); break;
            case "conversations": Show(await Get("api/direct-messages/conversations")); break;
            case "create":
                if (!Guid.TryParse(rest, out var otherId)) { Console.WriteLine("Usage: create <otherUserId>"); break; }
                var created = await SendJson(HttpMethod.Post, $"api/direct-messages/conversations/{otherId}");
                activeConversation = created.GetProperty("conversationId").GetGuid(); Console.WriteLine($"Conversation: {activeConversation}"); await Subscribe(activeConversation.Value); break;
            case "use":
                if (!Guid.TryParse(rest, out var useId)) { Console.WriteLine("Usage: use <conversationId>"); break; }
                activeConversation = useId; await Subscribe(useId); break;
            case "history":
                if (activeConversation is null) { Console.WriteLine("Choose a conversation with use or create first."); break; }
                var historyArgs = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var limit = historyArgs.Length > 0 && int.TryParse(historyArgs[0], out var parsed) ? Math.Clamp(parsed, 1, 100) : 50;
                var cursor = historyArgs.Length > 1 ? "&before=" + Uri.EscapeDataString(historyArgs[1]) : "";
                Show(await Get($"api/direct-messages/conversations/{activeConversation}/messages?limit={limit}{cursor}")); break;
            case "send":
                if (activeConversation is null || rest.Length == 0) { Console.WriteLine("Usage: send <text> (select a conversation first)"); break; }
                Show(await SendJson(HttpMethod.Post, $"api/direct-messages/conversations/{activeConversation}/messages", new { content = rest })); break;
            case "edit":
                var editParts = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (editParts.Length != 2 || !Guid.TryParse(editParts[0], out var editId)) { Console.WriteLine("Usage: edit <messageId> <text>"); break; }
                Show(await SendJson(HttpMethod.Put, $"api/direct-messages/messages/{editId}", new { content = editParts[1] })); break;
            case "delete":
                if (!Guid.TryParse(rest, out var deleteId)) { Console.WriteLine("Usage: delete <messageId>"); break; }
                await SendJson(HttpMethod.Delete, $"api/direct-messages/messages/{deleteId}"); Console.WriteLine("Message deleted."); break;
            case "read":
                if (activeConversation is null) { Console.WriteLine("Choose a conversation first."); break; }
                Show(await SendJson(HttpMethod.Put, $"api/direct-messages/conversations/{activeConversation}/read")); break;
            case "status": Console.WriteLine($"API: {baseUri}; SignalR: {hub.State}; active conversation: {activeConversation?.ToString() ?? "none"}"); break;
            case "exit": await hub.StopAsync(); await hub.DisposeAsync(); return;
            default: Console.WriteLine("Unknown command. Type help."); break;
        }
    }
    catch (Exception ex) { Console.WriteLine($"Request failed: {ex.Message}"); }
}
await hub.StopAsync();

async Task<JsonElement> Get(string path)
{
    using var response = await http.GetAsync(path); return await ReadResponse(response);
}
async Task<JsonElement> SendJson(HttpMethod method, string path, object? body = null)
{
    using var request = new HttpRequestMessage(method, path);
    if (body is not null) request.Content = JsonContent.Create(body);
    using var response = await http.SendAsync(request); return await ReadResponse(response);
}
async Task<JsonElement> ReadResponse(HttpResponseMessage response)
{
    var text = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode}: {text}");
    return string.IsNullOrWhiteSpace(text) ? JsonDocument.Parse("null").RootElement.Clone() : JsonDocument.Parse(text).RootElement.Clone();
}
async Task Subscribe(Guid id)
{
    if (hub.State != HubConnectionState.Connected) { Console.WriteLine("SignalR is not connected; REST still works."); return; }
    var accepted = await hub.InvokeAsync<bool>("SubscribeResource", "DIRECT_CONVERSATION", id);
    Console.WriteLine(accepted ? $"[SignalR] subscribed to conversation {id}" : $"[SignalR] subscription denied for {id}");
}

static HttpClient CreateHttpClient(Uri baseUri, bool trustLocalDevCert)
{
    var handler = new HttpClientHandler();
    if (trustLocalDevCert) handler.ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri?.IsLoopback == true;
    return new HttpClient(handler) { BaseAddress = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/") };
}
static void Show(JsonElement data) => Console.WriteLine(JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
static void PrintEvent(string name, JsonElement payload)
{
    var data = payload.TryGetProperty("event", out var evt) && evt.TryGetProperty("payload", out var body) ? body : payload;
    string Read(string key) => data.TryGetProperty(key, out var value) ? value.ToString() : "(not provided)";
    Console.WriteLine($"\n[SignalR] {name} | conversation={Read("conversationId")} | sender={Read("senderId")} | content={Read("content")} | message={Read("messageId")}");
}
static string ReadSecret()
{
    var value = new StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return value.ToString(); }
        if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; continue; }
        if (!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
    }
}
