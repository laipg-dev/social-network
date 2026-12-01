using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace SocialNetwork.Infrastructure.Persistence;

/// <summary>Serializes operations whose correctness depends on community membership or ban state.</summary>
internal static class CommunityTransactionLock
{
    public static async Task AcquireAsync(AppDbContext db, Guid communityId, CancellationToken ct)
    {
        // Every caller acquires the community row first, before locking or changing dependent rows.
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The Community lock must be acquired inside an active transaction.");
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT \"Id\" FROM \"Communities\" WHERE \"Id\" = @communityId FOR UPDATE";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "communityId";
        parameter.DbType = DbType.Guid;
        parameter.Value = communityId;
        command.Parameters.Add(parameter);
        var found = await command.ExecuteScalarAsync(ct);
        if (found is null or DBNull)
            throw new InvalidOperationException($"Community '{communityId}' does not exist while acquiring its transaction lock.");
    }
}
