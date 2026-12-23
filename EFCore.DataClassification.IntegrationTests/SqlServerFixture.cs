using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace EFCore.DataClassification.IntegrationTests;

/// <summary>
/// One SQL Server container for all tests. Every test gets its own database.
/// </summary>
/// <remarks>
/// Without Docker the tests are skipped, unless REQUIRE_SQLSERVER_TESTS is "true" (as in CI),
/// in which case they fail. SQLSERVER_TAG selects the version, such as "2019-latest".
/// </remarks>
public sealed class SqlServerFixture : IAsyncLifetime {
    private static readonly string Image =
        "mcr.microsoft.com/mssql/server:" + (Environment.GetEnvironmentVariable("SQLSERVER_TAG") ?? "2022-latest");

    private MsSqlContainer? _container;
    private string? _skipReason;

    public async Task InitializeAsync() {
        var required = string.Equals(
            Environment.GetEnvironmentVariable("REQUIRE_SQLSERVER_TESTS"), "true", StringComparison.OrdinalIgnoreCase);

        try {
            _container = new MsSqlBuilder(Image).Build();
            await _container.StartAsync();
        } catch (DockerUnavailableException exception) when (!required) {
            _skipReason = $"SQL Server tests need Docker, which is not available: {exception.Message}";
        }
    }

    public async Task DisposeAsync() {
        if (_container is not null)
            await _container.DisposeAsync();
    }

    /// <summary>
    /// Creates an empty database and returns its connection string. Skips the test without Docker.
    /// </summary>
    public async Task<string> CreateDatabaseAsync() {
        Skip.If(_skipReason is not null, _skipReason);

        var name = $"dc_{Guid.NewGuid():N}";
        var connectionString = new SqlConnectionStringBuilder(_container!.GetConnectionString());

        await Sql.ExecuteAsync(connectionString.ConnectionString, $"CREATE DATABASE [{name}];");

        connectionString.InitialCatalog = name;
        return connectionString.ConnectionString;
    }
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture> {
    public const string Name = "SQL Server";
}
