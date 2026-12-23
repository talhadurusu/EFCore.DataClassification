using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace EFCore.DataClassification.IntegrationTests;

/// <summary>
/// One SQL Server container for all tests. Every test gets its own database.
/// </summary>
/// <remarks>
/// Without Docker the tests are skipped, unless REQUIRE_SQLSERVER_TESTS is "true" (as in CI),
/// in which case they fail. SQLSERVER_TAG selects the version, such as "2017-latest".
/// </remarks>
public sealed class SqlServerFixture : IAsyncLifetime {
    private static readonly string Image =
        "mcr.microsoft.com/mssql/server:" + (Environment.GetEnvironmentVariable("SQLSERVER_TAG") ?? "2022-latest");

    private MsSqlContainer? _container;
    private string? _skipReason;

    /// <summary>
    /// Whether the server has native classification: SQL Server 2019 and later. Determined without the library.
    /// </summary>
    public bool HasNativeClassification { get; private set; }

    public async Task InitializeAsync() {
        var required = string.Equals(
            Environment.GetEnvironmentVariable("REQUIRE_SQLSERVER_TESTS"), "true", StringComparison.OrdinalIgnoreCase);

        try {
            _container = new MsSqlBuilder(Image).Build();
            await _container.StartAsync();
            HasNativeClassification = await Sql.HasNativeClassificationAsync(_container.GetConnectionString());
        } catch (DockerUnavailableException exception) when (!required) {
            _skipReason = $"SQL Server tests need Docker, which is not available: {exception.Message}";
        }
    }

    public async Task DisposeAsync() {
        if (_container is not null)
            await _container.DisposeAsync();
    }

    /// <summary>
    /// For tests that change native classification themselves, not through a migration.
    /// </summary>
    public Task<string> CreateDatabaseWithNativeClassificationAsync() {
        Skip.If(_skipReason is null && !HasNativeClassification, "This version of SQL Server has no native classification.");
        return CreateDatabaseAsync();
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
