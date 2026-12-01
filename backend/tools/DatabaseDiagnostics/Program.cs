using System.Data;
using Npgsql;

const string connectionVariable = "ConnectionStrings__DefaultConnection";
var connectionString = Environment.GetEnvironmentVariable(connectionVariable);
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.WriteLine($"Connection failed: environment variable {connectionVariable} is not set.");
    return 2;
}

var migrationIds = new[]
{
    "20261121013756_M4RealtimeOutbox",
    "20261121110001_M4RealtimeOutboxLease",
    "20261121064318_M4G2RoomMessaging",
    "20261121070051_M4G2NotificationSuppression",
    "20261129180323_M5DirectMessaging",
    "20261129185111_P12GroupConversations"
};

try
{
    var builder = new NpgsqlConnectionStringBuilder(connectionString);
    builder.Options = AppendReadOnlyOption(builder.Options);

    await using var connection = new NpgsqlConnection(builder.ConnectionString);
    await connection.OpenAsync();
    await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
    await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        await readOnly.ExecuteNonQueryAsync();

    Console.WriteLine("Connection succeeded.");

    await using (var cmd = new NpgsqlCommand(
        "SELECT current_database(), current_schema(), inet_server_addr()::text, inet_server_port(), current_setting('search_path')",
        connection, transaction))
    await using (var reader = await cmd.ExecuteReaderAsync())
    {
        await reader.ReadAsync();
        Console.WriteLine($"Current database: {reader.GetString(0)}");
        Console.WriteLine($"Current schema: {NullableString(reader, 1)}");
        Console.WriteLine($"Server address: {NullableString(reader, 2)}");
        Console.WriteLine($"Server port: {reader.GetInt32(3)}");
        Console.WriteLine($"Current search_path: {reader.GetString(4)}");
    }

    var tableSchemas = new List<string>();
    await using (var cmd = new NpgsqlCommand(
        "SELECT table_schema FROM information_schema.tables WHERE table_name = 'RealtimeOutboxMessages' AND table_type = 'BASE TABLE' ORDER BY table_schema",
        connection, transaction))
    await using (var reader = await cmd.ExecuteReaderAsync())
        while (await reader.ReadAsync()) tableSchemas.Add(reader.GetString(0));

    Console.WriteLine($"RealtimeOutboxMessages exists in any schema: {YesNo(tableSchemas.Count > 0)}" +
                      (tableSchemas.Count > 0 ? $" ({string.Join(", ", tableSchemas)})" : ""));

    await using (var cmd = new NpgsqlCommand("SELECT to_regclass('\"RealtimeOutboxMessages\"') IS NOT NULL", connection, transaction))
        Console.WriteLine($"RealtimeOutboxMessages resolvable through current search_path: {YesNo((bool)(await cmd.ExecuteScalarAsync())!)}");

    foreach (var schema in tableSchemas)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = @schema AND table_name = 'RealtimeOutboxMessages' AND column_name = 'ProcessingUntilUtc')",
            connection, transaction);
        cmd.Parameters.AddWithValue("schema", schema);
        Console.WriteLine($"ProcessingUntilUtc exists in {schema}.RealtimeOutboxMessages: {YesNo((bool)(await cmd.ExecuteScalarAsync())!)}");
    }

    var historySchemas = new List<string>();
    await using (var cmd = new NpgsqlCommand(
        "SELECT table_schema FROM information_schema.tables WHERE table_name = '__EFMigrationsHistory' AND table_type = 'BASE TABLE' ORDER BY table_schema",
        connection, transaction))
    await using (var reader = await cmd.ExecuteReaderAsync())
        while (await reader.ReadAsync()) historySchemas.Add(reader.GetString(0));

    Console.WriteLine($"__EFMigrationsHistory exists: {YesNo(historySchemas.Count > 0)}" +
                      (historySchemas.Count > 0 ? $" ({string.Join(", ", historySchemas)})" : ""));

    foreach (var schema in historySchemas)
    {
        var identifierBuilder = new NpgsqlCommandBuilder();
        var qualifiedHistory = $"{identifierBuilder.QuoteIdentifier(schema)}.{identifierBuilder.QuoteIdentifier("__EFMigrationsHistory")}";
        var recordedMigrations = new List<string>();
        await using (var cmd = new NpgsqlCommand(
            $"SELECT \"MigrationId\" FROM {qualifiedHistory} ORDER BY \"MigrationId\"",
            connection, transaction))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync()) recordedMigrations.Add(reader.GetString(0));

        Console.WriteLine($"Complete migration history in {schema}:");
        if (recordedMigrations.Count == 0) Console.WriteLine("  (empty)");
        foreach (var migrationId in recordedMigrations) Console.WriteLine($"  {migrationId}");

        foreach (var migrationId in migrationIds)
        {
            Console.WriteLine($"Migration recorded in {schema}: {migrationId}: {YesNo(recordedMigrations.Contains(migrationId, StringComparer.Ordinal))}");
        }
    }

    Console.WriteLine("Migration prerequisite snapshot (public/current schema):");
    var relevantTables = new[]
    {
        "RoomMessages", "RoomMessageAttachments", "Notifications", "PostReactions",
        "CommentReactions", "Conversations", "ConversationMembers"
    };
    foreach (var table in relevantTables)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = @table AND table_type = 'BASE TABLE')",
            connection, transaction);
        cmd.Parameters.AddWithValue("table", table);
        Console.WriteLine($"  table {table}: {YesNo((bool)(await cmd.ExecuteScalarAsync())!)}");
    }

    foreach (var table in new[] { "RealtimeOutboxMessages", "RoomMessagePins", "RoomMessageReactions", "RoomReadStates" })
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = @table AND table_type = 'BASE TABLE')",
            connection, transaction);
        cmd.Parameters.AddWithValue("table", table);
        Console.WriteLine($"  pending create-table target {table} already exists: {YesNo((bool)(await cmd.ExecuteScalarAsync())!)}");
    }

    var columnsToAdd = new (string Table, string Column)[]
    {
        ("RoomMessages", "QuarantinedAt"), ("RoomMessageAttachments", "StorageKey"),
        ("Notifications", "SuppressedAt"), ("PostReactions", "QuarantinedAt"),
        ("CommentReactions", "QuarantinedAt"), ("RealtimeOutboxMessages", "ProcessingUntilUtc"),
        ("Conversations", "DirectPairKey"), ("Conversations", "LastMessageAt"),
        ("ConversationMembers", "LastReadAt"), ("ConversationMembers", "Role")
    };
    foreach (var (table, column) in columnsToAdd)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = @table AND column_name = @column)",
            connection, transaction);
        cmd.Parameters.AddWithValue("table", table);
        cmd.Parameters.AddWithValue("column", column);
        Console.WriteLine($"  pre-existing column {table}.{column}: {YesNo((bool)(await cmd.ExecuteScalarAsync())!)}");
    }

    var expectedIndexes = new[]
    {
        "IX_RoomMessages_RoomId",
        "IX_RealtimeOutboxMessages_DispatchedAtUtc_NextAttemptAtUtc_Cre~"
    };
    foreach (var index in expectedIndexes)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT to_regclass(format('%I.%I', current_schema(), @index)) IS NOT NULL",
            connection, transaction);
        cmd.Parameters.AddWithValue("index", index);
        Console.WriteLine($"  prerequisite index {index}: {YesNo((bool)(await cmd.ExecuteScalarAsync())!)}");
    }

    foreach (var index in new[]
    {
        "IX_RoomMessages_RoomId_CreatedAt_Id", "IX_RoomMessagePins_MessageId",
        "IX_RoomMessagePins_PinnedById", "IX_RoomMessagePins_RoomId_RemovedAt_QuarantinedAt",
        "IX_RoomMessageReactions_MessageId_QuarantinedAt", "IX_RoomMessageReactions_UserId",
        "IX_RoomReadStates_LastReadMessageId", "IX_RoomReadStates_UserId",
        "IX_Notifications_ReferenceType_ReferenceId_SuppressedAt",
        "IX_RealtimeOutboxMessages_DispatchedAtUtc_ProcessingUntilUtc_N~",
        "IX_Conversations_DirectPairKey"
    })
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT to_regclass(format('%I.%I', current_schema(), @index)) IS NOT NULL",
            connection, transaction);
        cmd.Parameters.AddWithValue("index", index);
        Console.WriteLine($"  pending create-index target {index} already exists: {YesNo((bool)(await cmd.ExecuteScalarAsync())!)}");
    }

    await transaction.CommitAsync();
    return 0;
}
catch (NpgsqlException ex)
{
    // Deliberately omit exception messages and connection metadata, which may contain secrets.
    Console.WriteLine($"Connection or diagnostic query failed: {ex.GetType().Name}; SQLSTATE {ex.SqlState ?? "unavailable"}.");
    return 1;
}
catch (Exception ex)
{
    Console.WriteLine($"Diagnostic failed: {ex.GetType().Name}. Details suppressed.");
    return 1;
}

static string AppendReadOnlyOption(string? options)
{
    const string readOnly = "-c default_transaction_read_only=on";
    return string.IsNullOrWhiteSpace(options) ? readOnly : $"{options} {readOnly}";
}

static string YesNo(bool value) => value ? "yes" : "no";
static string NullableString(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? "(null)" : reader.GetString(ordinal);
