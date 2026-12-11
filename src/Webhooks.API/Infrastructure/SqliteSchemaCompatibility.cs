using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Webhooks.API.Infrastructure;

public static class SqliteSchemaCompatibility
{
    public static async Task EnsureAsync(WebhooksContext context, CancellationToken ct = default)
    {
        await context.Database.OpenConnectionAsync(ct);
        try
        {
            await AddColumnIfMissingAsync(
                context,
                "WebhookEventOutbox",
                "PublishedAt",
                "TEXT NULL",
                ct);
            await AddColumnIfMissingAsync(
                context,
                "WebhookDeliveries",
                "ReplayJobId",
                "TEXT NULL",
                ct);

            await context.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "WebhookReplayJobs" (
                    "ReplayJobId" TEXT NOT NULL CONSTRAINT "PK_WebhookReplayJobs" PRIMARY KEY,
                    "Status" TEXT NULL,
                    "FromCreatedAt" TEXT NULL,
                    "ToCreatedAt" TEXT NULL,
                    "EventType" TEXT NULL,
                    "ApplicationId" TEXT NULL,
                    "SubscriptionId" TEXT NULL,
                    "MaxEvents" INTEGER NOT NULL,
                    "MatchedEventCount" INTEGER NOT NULL,
                    "CreatedDeliveryCount" INTEGER NOT NULL,
                    "ErrorMessage" TEXT NULL,
                    "CreatedAt" TEXT NOT NULL,
                    "StartedAt" TEXT NULL,
                    "CompletedAt" TEXT NULL
                );
                """,
                ct);

            await context.Database.ExecuteSqlRawAsync(
                "CREATE INDEX IF NOT EXISTS \"IX_WebhookReplayJobs_Status_CreatedAt\" " +
                "ON \"WebhookReplayJobs\" (\"Status\", \"CreatedAt\");",
                ct);
            await context.Database.ExecuteSqlRawAsync(
                "CREATE INDEX IF NOT EXISTS \"IX_WebhookEventOutbox_IsProcessed_PublishedAt_CreatedAt\" " +
                "ON \"WebhookEventOutbox\" (\"IsProcessed\", \"PublishedAt\", \"CreatedAt\");",
                ct);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private static async Task AddColumnIfMissingAsync(
        WebhooksContext context,
        string tableName,
        string columnName,
        string columnDefinition,
        CancellationToken ct)
    {
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info($tableName) WHERE name = $columnName";

        var tableParameter = command.CreateParameter();
        tableParameter.ParameterName = "$tableName";
        tableParameter.Value = tableName;
        command.Parameters.Add(tableParameter);

        var columnParameter = command.CreateParameter();
        columnParameter.ParameterName = "$columnName";
        columnParameter.Value = columnName;
        command.Parameters.Add(columnParameter);

        var result = await command.ExecuteScalarAsync(ct);
        if (result is not null && Convert.ToInt64(result) > 0)
            return;

        var table = tableName.Replace("\"", "\"\"");
        var column = columnName.Replace("\"", "\"\"");
        await using var alterCommand = context.Database.GetDbConnection().CreateCommand();
        alterCommand.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {columnDefinition};";
        await alterCommand.ExecuteNonQueryAsync(ct);
    }
}
