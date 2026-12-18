using System.Diagnostics;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Middleware;

public sealed class RoomMessageApiTimingMiddleware(RequestDelegate next, ILogger<RoomMessageApiTimingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var operation = GetOperation(context.Request.Method, context.Request.Path.Value);
        if (operation is null)
        {
            await next(context);
            return;
        }

        var timer = Stopwatch.StartNew();
        using var databaseCapture = RoomMessageDbCommandInterceptor.BeginCapture();
        var outcome = "failed_or_cancelled";
        try
        {
            await next(context);
            outcome = "completed";
        }
        finally
        {
            timer.Stop();
            var database = databaseCapture.Snapshot();
            var roomId = Guid.TryParse(context.Request.RouteValues["roomId"]?.ToString(), out var parsedRoomId)
                ? parsedRoomId
                : (Guid?)null;
            var messageId = Guid.TryParse(context.Request.RouteValues["messageId"]?.ToString(), out var parsedMessageId)
                ? parsedMessageId
                : (Guid?)null;
            logger.LogInformation(
                "Room messaging API timing: {Operation} {TotalDurationMs} ms, DB commands {DbCommandCount} ({DbCommandDurationMs} ms), DB opens {DbConnectionOpenCount} ({DbConnectionOpenDurationMs} ms), outcome {Outcome} (room {RoomId}, message {MessageId})",
                operation, timer.Elapsed.TotalMilliseconds, database.CommandCount, database.CommandDurationMs,
                database.ConnectionOpenCount, database.ConnectionOpenDurationMs, outcome, roomId, messageId);
        }
    }

    private static string? GetOperation(string method, string? path)
    {
        if (path is null || !path.StartsWith("/api/rooms/", StringComparison.OrdinalIgnoreCase))
            return null;

        var normalizedPath = path.TrimEnd('/');
        if (HttpMethods.IsPost(method) && normalizedPath.EndsWith("/messages/with-images", StringComparison.OrdinalIgnoreCase))
            return "Message.CreateWithImages";
        if (HttpMethods.IsPost(method) && normalizedPath.EndsWith("/messages", StringComparison.OrdinalIgnoreCase))
            return "Message.Create";
        if (HttpMethods.IsGet(method) && normalizedPath.EndsWith("/messages/unread-count", StringComparison.OrdinalIgnoreCase))
            return "Message.UnreadCount";
        if (HttpMethods.IsGet(method) && normalizedPath.EndsWith("/messages", StringComparison.OrdinalIgnoreCase))
            return "Message.History";
        if (!normalizedPath.Contains("/messages/", StringComparison.OrdinalIgnoreCase)
            || !normalizedPath.EndsWith("/reaction", StringComparison.OrdinalIgnoreCase))
            return null;

        if (HttpMethods.IsPut(method)) return "Message.React";
        if (HttpMethods.IsDelete(method)) return "Message.Unreact";
        return null;
    }
}
