using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SocialNetwork.Infrastructure.Persistence;

public sealed class RoomMessageDbCommandInterceptor : DbCommandInterceptor
{
    private static readonly AsyncLocal<RoomMessageDbCommandCapture?> CurrentCapture = new();

    public static RoomMessageDbCommandCapture BeginCapture()
    {
        var capture = new RoomMessageDbCommandCapture(CurrentCapture.Value);
        CurrentCapture.Value = capture;
        return capture;
    }

    internal static void RecordCommand(TimeSpan duration) => CurrentCapture.Value?.RecordCommand(duration);
    internal static void RecordConnectionOpen(TimeSpan duration) => CurrentCapture.Value?.RecordConnectionOpen(duration);
    internal static void RestoreCapture(RoomMessageDbCommandCapture? capture) => CurrentCapture.Value = capture;

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        RecordCommand(eventData.Duration);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        RecordCommand(eventData.Duration);
        return ValueTask.FromResult(result);
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        RecordCommand(eventData.Duration);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        RecordCommand(eventData.Duration);
        return ValueTask.FromResult(result);
    }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        RecordCommand(eventData.Duration);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        object? result,
        CancellationToken cancellationToken = default)
    {
        RecordCommand(eventData.Duration);
        return ValueTask.FromResult(result);
    }

}

public sealed class RoomMessageDbConnectionInterceptor : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        RoomMessageDbCommandInterceptor.RecordConnectionOpen(eventData.Duration);

    public override Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        RoomMessageDbCommandInterceptor.RecordConnectionOpen(eventData.Duration);
        return Task.CompletedTask;
    }
}

public sealed class RoomMessageDbCommandCapture(RoomMessageDbCommandCapture? previous) : IDisposable
{
    private long commandCount;
    private long commandDurationTicks;
    private long connectionOpenCount;
    private long connectionOpenDurationTicks;
    private bool disposed;

    internal void RecordCommand(TimeSpan duration)
    {
        Interlocked.Increment(ref commandCount);
        Interlocked.Add(ref commandDurationTicks, duration.Ticks);
        previous?.RecordCommand(duration);
    }

    internal void RecordConnectionOpen(TimeSpan duration)
    {
        Interlocked.Increment(ref connectionOpenCount);
        Interlocked.Add(ref connectionOpenDurationTicks, duration.Ticks);
        previous?.RecordConnectionOpen(duration);
    }

    public RoomMessageDbCommandCaptureSnapshot Snapshot() => new(
        Interlocked.Read(ref commandCount),
        TimeSpan.FromTicks(Interlocked.Read(ref commandDurationTicks)).TotalMilliseconds,
        Interlocked.Read(ref connectionOpenCount),
        TimeSpan.FromTicks(Interlocked.Read(ref connectionOpenDurationTicks)).TotalMilliseconds);

    public void Dispose()
    {
        if (disposed) return;
        RoomMessageDbCommandInterceptor.RestoreCapture(previous);
        disposed = true;
    }
}

public sealed record RoomMessageDbCommandCaptureSnapshot(
    long CommandCount,
    double CommandDurationMs,
    long ConnectionOpenCount,
    double ConnectionOpenDurationMs);
