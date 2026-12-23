using Microsoft.Data.SqlClient;

namespace EFCore.DataClassification.IntegrationTests;

/// <summary>
/// A classified column as SQL Server reports it.
/// </summary>
internal sealed record Classification(
    string Schema, string Table, string Column, string? Label, string? InformationType, string? Rank);

/// <summary>
/// One DataClassification extended property of a column.
/// </summary>
internal sealed record ExtendedProperty(string Schema, string Table, string Column, string Name, string Value);

internal static class Sql {
    public static async Task ExecuteAsync(string connectionString, string sql) {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Makes SQL Server compile every query again. Compiling can block where running a cached plan does not.
    /// </summary>
    public static Task ClearPlanCacheAsync(string connectionString)
        => ExecuteAsync(connectionString, "DBCC FREEPROCCACHE WITH NO_INFOMSGS;");

    public static async Task<bool> HasNativeClassificationAsync(string connectionString)
        => (await QueryAsync(connectionString,
            "SELECT COUNT(*) FROM sys.all_views WHERE name = N'sensitivity_classifications';",
            r => r.GetInt32(0))).Single() == 1;

    public static Task<List<Classification>> ClassificationsAsync(string connectionString)
        => QueryAsync(connectionString,
            """
            SELECT SCHEMA_NAME(o.schema_id), o.name, c.name,
                   CAST(sc.label AS nvarchar(128)), CAST(sc.information_type AS nvarchar(128)), sc.rank_desc
            FROM sys.sensitivity_classifications sc
            JOIN sys.objects o ON o.object_id = sc.major_id
            JOIN sys.columns c ON c.object_id = sc.major_id AND c.column_id = sc.minor_id
            ORDER BY 1, 2, 3;
            """,
            r => new Classification(r.GetString(0), r.GetString(1), r.GetString(2), Text(r, 3), Text(r, 4), Text(r, 5)));

    public static Task<List<ExtendedProperty>> ExtendedPropertiesAsync(string connectionString)
        => QueryAsync(connectionString,
            """
            SELECT SCHEMA_NAME(o.schema_id), o.name, c.name, ep.name, CAST(ep.value AS nvarchar(128))
            FROM sys.extended_properties ep
            JOIN sys.objects o ON o.object_id = ep.major_id
            JOIN sys.columns c ON c.object_id = ep.major_id AND c.column_id = ep.minor_id
            WHERE ep.class = 1
              AND ep.name IN (N'DataClassification:Label', N'DataClassification:InformationType', N'DataClassification:Rank')
            ORDER BY 1, 2, 3, 4;
            """,
            r => new ExtendedProperty(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));

    private static async Task<List<T>> QueryAsync<T>(string connectionString, string sql, Func<SqlDataReader, T> map) {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var results = new List<T>();
        while (await reader.ReadAsync())
            results.Add(map(reader));

        return results;
    }

    private static string? Text(SqlDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
