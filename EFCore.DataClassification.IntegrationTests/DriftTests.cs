using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.IntegrationTests;

/// <summary>
/// Complex type columns, reading the classification of a database and comparing it with the model.
/// </summary>
[Collection(SqlServerCollection.Name)]
public class DriftTests {
    private readonly SqlServerFixture _server;

    public DriftTests(SqlServerFixture server) => _server = server;

    [SkippableFact]
    public async Task ComplexTypeColumn_IsClassified() {
        var db = await _server.CreateDatabaseAsync();

        await MigrationRunner.ApplyAsync(db, null, Model);

        Assert.Equal(
            new[] {
                new Classification("dbo", "Customers", "Email", "Confidential - GDPR", "Personal Data", "MEDIUM"),
                new Classification("dbo", "Customers", "Home_Street", "Confidential - GDPR", "Contact Info", "MEDIUM")
            },
            await Sql.ClassificationsAsync(db));
    }

    [SkippableFact]
    public async Task Reader_ReturnsNativeClassificationAndExtendedProperties() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Model);
        await using var context = MigrationRunner.CreateContext(db, Model);

        var classifications = await context.Database.GetDataClassificationsAsync();

        Assert.Equal(
            new[] {
                new DatabaseColumnClassification("dbo", "Customers", "Email",
                    new("Confidential - GDPR", "Personal Data", "MEDIUM"),
                    new("Confidential - GDPR", "Personal Data", "Medium")),
                new DatabaseColumnClassification("dbo", "Customers", "Home_Street",
                    new("Confidential - GDPR", "Contact Info", "MEDIUM"),
                    new("Confidential - GDPR", "Contact Info", "Medium"))
            },
            classifications);
    }

    [SkippableFact]
    public async Task Drift_IsEmptyAfterTheMigration() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Model);
        await using var context = MigrationRunner.CreateContext(db, Model);

        var report = await context.Database.GetDataClassificationDriftAsync(includeTablesOutsideModel: true);

        Assert.True(report.NativeClassificationSupported);
        Assert.Empty(report.Items);
        await context.Database.EnsureNoDataClassificationDriftAsync();
    }

    [SkippableFact]
    public async Task Drift_AfterANativeClassificationIsDropped() {
        var db = await MigratedAsync("DROP SENSITIVITY CLASSIFICATION FROM dbo.Customers.Email;");
        await using var context = MigrationRunner.CreateContext(db, Model);

        var item = Assert.Single((await context.Database.GetDataClassificationDriftAsync()).Items);

        Assert.Equal(
            (DataClassificationDriftKind.Missing, DataClassificationSource.Native, "Email"),
            (item.Kind, item.Source!.Value, item.Column));
        var exception = await Assert.ThrowsAsync<DataClassificationException>(
            () => context.Database.EnsureNoDataClassificationDriftAsync());
        Assert.Contains("Missing (Native) dbo.Customers.Email", exception.Message);
    }

    [SkippableFact]
    public async Task Drift_AfterAnExtendedPropertyIsChanged() {
        var db = await MigratedAsync(
            """
            EXEC sys.sp_updateextendedproperty @name = N'DataClassification:Rank', @value = N'Low',
                @level0type = N'SCHEMA', @level0name = N'dbo',
                @level1type = N'TABLE', @level1name = N'Customers',
                @level2type = N'COLUMN', @level2name = N'Email';
            """);
        await using var context = MigrationRunner.CreateContext(db, Model);

        var item = Assert.Single((await context.Database.GetDataClassificationDriftAsync()).Items);

        Assert.Equal(
            (DataClassificationDriftKind.Changed, DataClassificationSource.ExtendedProperties, "Email"),
            (item.Kind, item.Source!.Value, item.Column));
        Assert.Equal(new[] { "Rank" }, item.ChangedFields);
        Assert.Equal(("Medium", "Low"), (item.Expected!.Rank, item.Actual!.Rank));
    }

    [SkippableFact]
    public async Task Drift_AfterUnexpectedClassificationsAreAdded() {
        var db = await MigratedAsync(
            """
            ADD SENSITIVITY CLASSIFICATION TO dbo.Customers.Id WITH (LABEL = 'Manual');
            CREATE TABLE dbo.Legacy (Secret nvarchar(10) NULL);
            ADD SENSITIVITY CLASSIFICATION TO dbo.Legacy.Secret WITH (LABEL = 'Manual');
            """);
        await using var context = MigrationRunner.CreateContext(db, Model);

        var modelOnly = await context.Database.GetDataClassificationDriftAsync();
        var all = await context.Database.GetDataClassificationDriftAsync(includeTablesOutsideModel: true);

        Assert.Equal(new[] { "Unexpected Customers.Id" }, modelOnly.Items.Select(Short));
        Assert.Equal(new[] { "Unexpected Customers.Id", "Unexpected Legacy.Secret" }, all.Items.Select(Short));
    }

    [SkippableFact]
    public async Task Drift_AfterAColumnIsDropped() {
        var db = await MigratedAsync(
            """
            DROP SENSITIVITY CLASSIFICATION FROM dbo.Customers.Email;
            ALTER TABLE dbo.Customers DROP COLUMN Email;
            """);
        await using var context = MigrationRunner.CreateContext(db, Model);

        var report = await context.Database.GetDataClassificationDriftAsync();

        Assert.Equal(new[] { "MissingColumn Customers.Email" }, report.Items.Select(Short));
    }

    [SkippableFact]
    public async Task Drift_ReadsInsideTheCurrentTransaction() {
        var db = await MigratedAsync("SELECT 1;");
        await using var context = MigrationRunner.CreateContext(db, Model);
        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlRawAsync("DROP SENSITIVITY CLASSIFICATION FROM dbo.Customers.Email;");

        using var cancellation = new CancellationTokenSource();
        var reading = context.Database.GetDataClassificationDriftAsync(cancellation.Token);
        if (await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(10))) != reading) {
            var waiting = await Sql.WaitingRequestsAsync(db);
            await cancellation.CancelAsync();
            await Record.ExceptionAsync(() => reading);
            Assert.Fail($"The reader is blocked:{Environment.NewLine}{waiting}");
        }

        var report = await reading;

        Assert.Equal(new[] { "Missing Customers.Email" }, report.Items.Select(Short));
    }

    [SkippableFact]
    public async Task Drift_ResolvesATableWithoutSchema_InTheDefaultSchemaOfTheUser() {
        var db = await _server.CreateDatabaseAsync();
        await Sql.ExecuteAsync(db, "CREATE SCHEMA [app];");
        var asUser = await CreateUserAsync(db, "app", "ALTER ROLE db_owner ADD MEMBER");
        await MigrationRunner.ApplyAsync(asUser, null, Model);

        await using var asOwnSchema = MigrationRunner.CreateContext(asUser, Model);
        Assert.Empty((await asOwnSchema.Database.GetDataClassificationDriftAsync()).Items);

        // For a user whose default schema is dbo, the table does not exist.
        await using var asDbo = MigrationRunner.CreateContext(db, Model);
        Assert.Equal(
            new[] { "MissingTable Customers." },
            (await asDbo.Database.GetDataClassificationDriftAsync()).Items.Select(Short));
    }

    [SkippableFact]
    public async Task LoginWithoutPermission_GetsAnError_NotAnEmptyResult() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Model);
        var asUser = await CreateUserAsync(db, "dbo", "GRANT SELECT ON SCHEMA::dbo TO");
        await using var context = MigrationRunner.CreateContext(asUser, Model);

        var read = await Assert.ThrowsAsync<DataClassificationException>(
            () => context.Database.GetDataClassificationsAsync());
        var drift = await Assert.ThrowsAsync<DataClassificationException>(
            () => context.Database.GetDataClassificationDriftAsync());

        Assert.Contains("VIEW ANY SENSITIVITY CLASSIFICATION", read.Message);
        Assert.Contains("VIEW ANY SENSITIVITY CLASSIFICATION", drift.Message);

        var user = new SqlConnectionStringBuilder(asUser).UserID;
        await Sql.ExecuteAsync(db, $"GRANT VIEW DEFINITION TO [{user}];");
        await Sql.ExecuteAsync(db, $"GRANT VIEW ANY SENSITIVITY CLASSIFICATION TO [{user}];");

        Assert.Empty((await context.Database.GetDataClassificationDriftAsync()).Items);
    }

    private async Task<string> MigratedAsync(string sql) {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Model);
        await Sql.ExecuteAsync(db, sql);
        return db;
    }

    private static async Task<string> CreateUserAsync(string db, string schema, string grant) {
        var login = $"dc_{Guid.NewGuid():N}";
        var password = $"Aa1!{Guid.NewGuid():N}";

        await Sql.ExecuteAsync(db, $"CREATE LOGIN [{login}] WITH PASSWORD = N'{password}';");
        await Sql.ExecuteAsync(db, $"CREATE USER [{login}] FOR LOGIN [{login}] WITH DEFAULT_SCHEMA = [{schema}];");
        await Sql.ExecuteAsync(db, $"{grant} [{login}];");

        return new SqlConnectionStringBuilder(db) { UserID = login, Password = password }.ConnectionString;
    }

    private static string Short(DataClassificationDriftItem item) => $"{item.Kind} {item.Table}.{item.Column}";

    private static void Model(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Customer>(b => {
            b.ToTable("Customers");
            b.ComplexProperty(c => c.Home);
        });

    private class Customer {
        public int Id { get; set; }
        [DataClassification("Confidential - GDPR", "Personal Data", SensitivityRank.Medium)]
        public string Email { get; set; } = "";
        public Address Home { get; set; } = new();
    }

    private class Address {
        [DataClassification("Confidential - GDPR", "Contact Info", SensitivityRank.Medium)]
        public string Street { get; set; } = "";
    }
}
