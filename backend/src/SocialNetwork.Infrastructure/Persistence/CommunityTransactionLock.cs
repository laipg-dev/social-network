using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Diagnostics;
using System.Data;

namespace SocialNetwork.Infrastructure.Persistence;

/// <summary>Serializes operations whose correctness depends on community membership or ban state.</summary>
internal static class CommunityTransactionLock
{
    public static Task AcquireAsync(AppDbContext db, Guid communityId, CancellationToken ct) =>
        AcquireAsync(db, communityId, "FOR UPDATE", ct);

    // Read-only checks may share the lock, while membership and ban writers retain the exclusive lock.
    public static Task AcquireReadAsync(AppDbContext db, Guid communityId, CancellationToken ct) =>
        AcquireAsync(db, communityId, "FOR SHARE", ct);

    public static async Task<RoomCommunityLockInfo?> AcquireForRoomAsync(AppDbContext db, Guid roomId, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The Community lock must be acquired inside an active transaction.");
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT c.\"Id\", r.\"IsPublic\" FROM \"Rooms\" AS r JOIN \"Communities\" AS c ON c.\"Id\" = r.\"CommunityId\" WHERE r.\"Id\" = @roomId FOR UPDATE OF c";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "roomId";
        parameter.DbType = DbType.Guid;
        parameter.Value = roomId;
        command.Parameters.Add(parameter);
        var timer = Stopwatch.StartNew();
        await using var reader = await command.ExecuteReaderAsync(ct);
        var found = await reader.ReadAsync(ct);
        timer.Stop();
        RoomMessageDbCommandInterceptor.RecordCommand(timer.Elapsed);
        if (!found)
        {
            return null;
        }

        return new RoomCommunityLockInfo(reader.GetGuid(0), reader.GetBoolean(1));
    }

    private static async Task AcquireAsync(AppDbContext db, Guid communityId, string lockMode, CancellationToken ct)
    {
        var found = await ExecuteLockQueryAsync(
            db,
            $"SELECT \"Id\" FROM \"Communities\" WHERE \"Id\" = @communityId {lockMode}",
            "communityId",
            communityId,
            ct);
        if (found is null or DBNull)
            throw new InvalidOperationException($"Community '{communityId}' does not exist while acquiring its transaction lock.");
    }

    private static async Task<object?> ExecuteLockQueryAsync(
        AppDbContext db,
        string commandText,
        string parameterName,
        Guid parameterValue,
        CancellationToken ct)
    {
        // Every caller acquires the community row first, before locking or changing dependent rows.
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The Community lock must be acquired inside an active transaction.");
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = commandText;
        var parameter = command.CreateParameter();
        parameter.ParameterName = parameterName;
        parameter.DbType = DbType.Guid;
        parameter.Value = parameterValue;
        command.Parameters.Add(parameter);
        var timer = Stopwatch.StartNew();
        var found = await command.ExecuteScalarAsync(ct);
        timer.Stop();
        RoomMessageDbCommandInterceptor.RecordCommand(timer.Elapsed);
        return found;
    }
}

internal sealed record RoomCommunityLockInfo(Guid CommunityId, bool IsPublic);
