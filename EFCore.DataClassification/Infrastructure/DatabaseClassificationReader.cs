using System.Data.Common;
using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// Reads tables, columns and classification metadata from the system views. Never writes.
    /// </summary>
    internal static class DatabaseClassificationReader {

        private const int LockTimeoutError = 1222;

        // The command has a parameter, so it runs in its own scope: SQL Server restores both settings afterwards.
        // XACT_ABORT ON would roll back the transaction of the caller on a lock timeout.
        internal const string ReadWithoutWaitingSql =
            "SET XACT_ABORT OFF; SET LOCK_TIMEOUT 0; " + ReadSql;

        internal const string ReadSql = "EXEC sys.sp_executesql @sql;";

        // In a transaction that has changed a classification, newer versions of the optimizer do not skip statistics
        // that they cannot create, but retry without end. Only sent to SQL Server 2019 and later: the hint is newer
        // than the oldest supported version, and there is nothing to block on without native classification.
        internal const string OptimizerHint = " OPTION (USE HINT('QUERY_OPTIMIZER_COMPATIBILITY_LEVEL_110'))";

        internal const string ServerSql =
            "SELECT SCHEMA_NAME(), " +
            "CAST(CASE WHEN " + DataClassificationColumns.SupportsSensitivityClassificationCondition +
            " THEN 1 ELSE 0 END AS bit), " +
            "HAS_PERMS_BY_NAME(QUOTENAME(DB_NAME()), N'DATABASE', N'VIEW DEFINITION'), " +
            "HAS_PERMS_BY_NAME(QUOTENAME(DB_NAME()), N'DATABASE', N'VIEW ANY SENSITIVITY CLASSIFICATION'), " +
            "@@TRANCOUNT;";

        internal const string ColumnsSql =
            """
            SELECT SCHEMA_NAME(t.schema_id), t.name, c.name, c.is_computed
            FROM sys.tables t
            JOIN sys.columns c ON c.object_id = t.object_id
            """;

        internal const string ExtendedPropertiesSql =
            $"""
            SELECT SCHEMA_NAME(t.schema_id), t.name, c.name, ep.name, CAST(ep.value AS nvarchar(4000))
            FROM sys.extended_properties ep
            JOIN sys.tables t ON t.object_id = ep.major_id
            JOIN sys.columns c ON c.object_id = ep.major_id AND c.column_id = ep.minor_id
            WHERE ep.class = 1
              AND ep.name IN (N'{DataClassificationConstants.Label}', N'{DataClassificationConstants.InformationType}', N'{DataClassificationConstants.Rank}')
            """;

        // Only sent to engines that have the view.
        internal const string NativeSql =
            """
            SELECT SCHEMA_NAME(t.schema_id), t.name, c.name,
                   CAST(sc.label AS nvarchar(128)), CAST(sc.information_type AS nvarchar(128)),
                   CAST(sc.rank_desc AS nvarchar(128))
            FROM sys.sensitivity_classifications sc
            JOIN sys.tables t ON t.object_id = sc.major_id
            JOIN sys.columns c ON c.object_id = sc.major_id AND c.column_id = sc.minor_id
            """;

        public static DbContext GetSqlServerContext(DatabaseFacade database) {
            ArgumentNullException.ThrowIfNull(database);

            if (!database.IsSqlServer()) {
                throw new DataClassificationException(
                    $"Data classification can only be read from SQL Server, but the provider is '{database.ProviderName}'.");
            }

            return database.GetService<ICurrentDbContext>().Context;
        }

        public static async Task<DatabaseSnapshot> ReadAsync(DatabaseFacade database, CancellationToken cancellationToken) {
            GetSqlServerContext(database);

            // The connection belongs to the DbContext: open and close it, but do not dispose it.
            await database.OpenConnectionAsync(cancellationToken);
            try {
                var server = (await QueryAsync(database, ServerSql, r => (
                    DefaultSchema: r.GetString(0),
                    Native: r.GetBoolean(1),
                    ViewDefinition: Permission(r, 2),
                    ViewClassification: Permission(r, 3),
                    InTransaction: r.GetInt32(4) > 0), cancellationToken)).Single();

                EnsurePermissions(server.Native, server.ViewDefinition, server.ViewClassification);

                // Without native classification there is no change of it to block on.
                var avoidBlocking = server.InTransaction && server.Native;

                var columns = await QueryCatalogAsync(database, avoidBlocking, ColumnsSql,
                    r => new DatabaseColumn(r.GetString(0), r.GetString(1), r.GetString(2), r.GetBoolean(3)), cancellationToken);

                var extended = await QueryCatalogAsync(database, avoidBlocking, ExtendedPropertiesSql, r => (
                    Column: new DatabaseColumn(r.GetString(0), r.GetString(1), r.GetString(2)),
                    Name: r.GetString(3),
                    Value: Text(r, 4)), cancellationToken);

                var native = server.Native
                    ? await QueryCatalogAsync(database, avoidBlocking, NativeSql, r => (
                        Column: new DatabaseColumn(r.GetString(0), r.GetString(1), r.GetString(2)),
                        Values: DataClassificationColumns.Normalize(Text(r, 3), Text(r, 4), Text(r, 5))), cancellationToken)
                    : new();

                return new DatabaseSnapshot(
                    server.DefaultSchema, server.Native, columns, Combine(native, extended));
            } finally {
                await database.CloseConnectionAsync();
            }
        }

        /// <summary>
        /// Without these permissions SQL Server hides metadata, which would look like missing classifications.
        /// </summary>
        internal static void EnsurePermissions(bool native, bool viewDefinition, bool viewClassification) {
            var missing = new List<string>();

            if (!viewDefinition)
                missing.Add("VIEW DEFINITION");

            // The permission does not exist on engines without native classification.
            if (native && !viewClassification)
                missing.Add("VIEW ANY SENSITIVITY CLASSIFICATION");

            if (missing.Count > 0) {
                throw new DataClassificationException(
                    "The classification of the database cannot be read: the user is missing the database permission " +
                    $"{string.Join(" and ", missing)}.");
            }
        }

        internal static List<DatabaseColumnClassification> Combine(
            IEnumerable<(DatabaseColumn Column, DataClassificationValues? Values)> native,
            IEnumerable<(DatabaseColumn Column, string Name, string? Value)> extended) {
            var nativeValues = native.ToDictionary(n => n.Column, n => n.Values);

            var extendedValues = extended
                .GroupBy(e => e.Column)
                .ToDictionary(g => g.Key, g => {
                    var values = g.ToDictionary(e => e.Name, e => e.Value, StringComparer.OrdinalIgnoreCase);

                    // Not normalized like the model values: a stored rank "None" is not what a migration writes.
                    return new DataClassificationValues(
                        values.GetValueOrDefault(DataClassificationConstants.Label),
                        values.GetValueOrDefault(DataClassificationConstants.InformationType),
                        values.GetValueOrDefault(DataClassificationConstants.Rank));
                });

            return nativeValues.Keys.Union(extendedValues.Keys)
                .Select(c => new DatabaseColumnClassification(
                    c.Schema, c.Table, c.Column, nativeValues.GetValueOrDefault(c), extendedValues.GetValueOrDefault(c)))
                .Where(c => c.Native is not null || c.ExtendedProperties is not null)
                .OrderBy(c => c.Schema, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Table, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Column, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Queries system views, also in a transaction that has changed them.
        /// </summary>
        /// <remarks>
        /// To compile such a query, SQL Server may create statistics on a system table in a transaction of its own.
        /// That one waits for the locks of the current transaction, which waits for the query: it blocks until the
        /// command times out. Without waiting for locks, SQL Server skips the statistics and runs the query.
        /// </remarks>
        private static async Task<List<T>> QueryCatalogAsync<T>(
            DatabaseFacade database, bool avoidBlocking, string sql, Func<DbDataReader, T> map,
            CancellationToken cancellationToken) {
            if (!avoidBlocking)
                return await QueryAsync(database, sql, map, cancellationToken);

            sql += OptimizerHint;

            try {
                return await QueryAsync(database, ReadWithoutWaitingSql, map, cancellationToken, sql);
            } catch (SqlException exception) when (exception.Number == LockTimeoutError) {
                // Another connection holds the lock. Wait for it as usual: the query has been compiled by now.
                return await QueryAsync(database, ReadSql, map, cancellationToken, sql);
            }
        }

        private static async Task<List<T>> QueryAsync<T>(
            DatabaseFacade database, string sql, Func<DbDataReader, T> map, CancellationToken cancellationToken,
            string? innerSql = null) {
            await using var command = database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            command.Transaction = database.CurrentTransaction?.GetDbTransaction();

            if (innerSql is not null)
                command.Parameters.Add(new SqlParameter("@sql", innerSql));

            if (database.GetCommandTimeout() is { } timeout)
                command.CommandTimeout = timeout;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var results = new List<T>();
            while (await reader.ReadAsync(cancellationToken))
                results.Add(map(reader));

            return results;
        }

        private static bool Permission(DbDataReader reader, int ordinal)
            => !reader.IsDBNull(ordinal) && reader.GetInt32(ordinal) == 1;

        private static string? Text(DbDataReader reader, int ordinal)
            => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }
}
