using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.IntegrationTests;

/// <summary>
/// Runs migrations against SQL Server and reads the metadata back from the system views.
/// </summary>
[Collection(SqlServerCollection.Name)]
public class SensitivityClassificationTests {
    private readonly SqlServerFixture _server;

    public SensitivityClassificationTests(SqlServerFixture server) => _server = server;

    private static readonly Classification EmailHigh = new("dbo", "Users", "Email", "PII", "Email", "HIGH");

    [SkippableFact]
    public async Task CreateTable_WritesClassificationAndExtendedProperties() {
        var db = await _server.CreateDatabaseAsync();

        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.High));

        await AssertNativeAsync(db, EmailHigh);
        Assert.Equal(Properties("dbo", "Users", "Email", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task AddClassification_ToExistingColumn() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(null));
        await AssertNativeAsync(db);

        await MigrationRunner.ApplyAsync(db, Users(null), Users(SensitivityRank.High));

        await AssertNativeAsync(db, EmailHigh);
        Assert.Equal(Properties("dbo", "Users", "Email", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task ChangeClassification() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.High));

        await MigrationRunner.ApplyAsync(db, Users(SensitivityRank.High), Users(SensitivityRank.Critical));

        await AssertNativeAsync(db, EmailHigh with { Rank = "CRITICAL" });
        Assert.Equal(Properties("dbo", "Users", "Email", "PII", "Email", "Critical"), await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task RemoveClassification() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.High));
        await AssertNativeAsync(db, EmailHigh);
        Assert.Equal(Properties("dbo", "Users", "Email", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));

        await MigrationRunner.ApplyAsync(db, Users(SensitivityRank.High), Users(null));

        await AssertNativeAsync(db);
        Assert.Empty(await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task RenameColumn_MovesClassification() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.High));
        await Sql.ClearPlanCacheAsync(db);

        await MigrationRunner.ApplyAsync(
            db, Users(SensitivityRank.High), Users(SensitivityRank.High, column: "EmailAddress"));

        await AssertNativeAsync(db, EmailHigh with { Column = "EmailAddress" });
        Assert.Equal(
            Properties("dbo", "Users", "EmailAddress", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task RenameTableAndColumn_WithChangedClassification() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.High));

        await MigrationRunner.ApplyAsync(
            db, Users(SensitivityRank.High), Users(SensitivityRank.Critical, "Accounts", "EmailAddress"));

        await AssertNativeAsync(db, new Classification("dbo", "Accounts", "EmailAddress", "PII", "Email", "CRITICAL"));
        Assert.Equal(
            Properties("dbo", "Accounts", "EmailAddress", "PII", "Email", "Critical"),
            await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task RenameTableAndColumn_WithRemovedClassification() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.High));
        await AssertNativeAsync(db, EmailHigh);
        Assert.Equal(Properties("dbo", "Users", "Email", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));

        await MigrationRunner.ApplyAsync(db, Users(SensitivityRank.High), Users(null, "Accounts", "EmailAddress"));

        await AssertNativeAsync(db);
        Assert.Empty(await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task RebuiltComputedColumn_KeepsExtendedProperties_AndHasNoNativeClassification() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Computed("[Name]"));

        await MigrationRunner.ApplyAsync(db, Computed("[Name]"), Computed("[Name] + N'!'"));

        // SQL Server does not support native classification of computed columns.
        await AssertNativeAsync(db);
        Assert.Equal(Properties("dbo", "Users", "Display", "PII", "Name", "High"), await Sql.ExtendedPropertiesAsync(db));

        await using var context = MigrationRunner.CreateContext(db, Computed("[Name] + N'!'"));
        Assert.Empty((await context.Database.GetDataClassificationDriftAsync()).Items);
    }

    [SkippableFact]
    public async Task ComputedColumn_ThatBecomesRegular_GetsNativeClassification_AndLosesItAgain() {
        var db = await _server.CreateDatabaseAsync();
        var computed = Computed("[Name]");
        Action<ModelBuilder> regular = mb => mb.Entity<Person>(b => {
            b.ToTable("Users");
            b.Property<string>("Display").HasDataClassification("PII", "Name", SensitivityRank.High);
        });
        await MigrationRunner.ApplyAsync(db, null, computed);

        await MigrationRunner.ApplyAsync(db, computed, regular);

        await AssertNativeAsync(db, new Classification("dbo", "Users", "Display", "PII", "Name", "HIGH"));
        Assert.Equal(Properties("dbo", "Users", "Display", "PII", "Name", "High"), await Sql.ExtendedPropertiesAsync(db));

        await MigrationRunner.ApplyAsync(db, regular, computed);

        await AssertNativeAsync(db);
        Assert.Equal(Properties("dbo", "Users", "Display", "PII", "Name", "High"), await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task SharedTphColumn_UsesTheClassifiedSibling() {
        var db = await _server.CreateDatabaseAsync();

        await MigrationRunner.ApplyAsync(db, null, mb => {
            mb.Entity<Person>().ToTable("People");
            mb.Entity<Alpha>().Property(a => a.Note).HasColumnName("Note");
            mb.Entity<Beta>().Property(b => b.Note).HasColumnName("Note")
                .HasDataClassification("PII", "Note", SensitivityRank.Low);
        });

        await AssertNativeAsync(db, new Classification("dbo", "People", "Note", "PII", "Note", "LOW"));
        Assert.Equal(Properties("dbo", "People", "Note", "PII", "Note", "Low"), await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task DropClassifiedColumn() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.High));
        await AssertNativeAsync(db, EmailHigh);
        Assert.Equal(Properties("dbo", "Users", "Email", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));

        await MigrationRunner.ApplyAsync(db, Users(SensitivityRank.High), mb => mb.Entity<Person>(b => {
            b.ToTable("Users");
            b.Ignore(p => p.Value);
        }));

        await AssertNativeAsync(db);
        Assert.Empty(await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task NamesContainingDots() {
        var db = await _server.CreateDatabaseAsync();
        var classified = Users(SensitivityRank.High, "My.Table", "E.mail]");

        await MigrationRunner.ApplyAsync(db, null, classified);

        await AssertNativeAsync(db, EmailHigh with { Table = "My.Table", Column = "E.mail]" });
        Assert.Equal(
            Properties("dbo", "My.Table", "E.mail]", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));

        await MigrationRunner.ApplyAsync(db, classified, Users(null, "My.Table", "E.mail]"));

        await AssertNativeAsync(db);
        Assert.Empty(await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task UnqualifiedTable_OfUserWhoseDefaultSchemaIsNotDbo() {
        var db = await _server.CreateDatabaseAsync();
        var asUser = await CreateUserWithDefaultSchemaAppAsync(db);

        await MigrationRunner.ApplyAsync(asUser, null, Users(SensitivityRank.High));

        await AssertNativeAsync(db, EmailHigh with { Schema = "app" });
        Assert.Equal(Properties("app", "Users", "Email", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));

        await MigrationRunner.ApplyAsync(asUser, Users(SensitivityRank.High), Users(null));

        await AssertNativeAsync(db);
        Assert.Empty(await Sql.ExtendedPropertiesAsync(db));
    }

    [SkippableFact]
    public async Task UnqualifiedTableInDbo_ChangedByUserWithAnotherDefaultSchema() {
        var db = await _server.CreateDatabaseAsync();
        await MigrationRunner.ApplyAsync(db, null, Users(null));
        var asUser = await CreateUserWithDefaultSchemaAppAsync(db);

        await MigrationRunner.ApplyAsync(asUser, Users(null), Users(SensitivityRank.High));

        await AssertNativeAsync(db, EmailHigh);
        Assert.Equal(Properties("dbo", "Users", "Email", "PII", "Email", "High"), await Sql.ExtendedPropertiesAsync(db));

        await MigrationRunner.ApplyAsync(asUser, Users(SensitivityRank.High), Users(null));

        await AssertNativeAsync(db);
        Assert.Empty(await Sql.ExtendedPropertiesAsync(db));
    }

    private static async Task<string> CreateUserWithDefaultSchemaAppAsync(string db) {
        var login = $"dc_{Guid.NewGuid():N}";
        var password = $"Aa1!{Guid.NewGuid():N}";

        await Sql.ExecuteAsync(db, $"CREATE LOGIN [{login}] WITH PASSWORD = N'{password}';");
        await Sql.ExecuteAsync(db, "CREATE SCHEMA [app];");
        await Sql.ExecuteAsync(db, $"CREATE USER [{login}] FOR LOGIN [{login}] WITH DEFAULT_SCHEMA = [app];");
        await Sql.ExecuteAsync(db, $"ALTER ROLE db_owner ADD MEMBER [{login}];");

        return new SqlConnectionStringBuilder(db) { UserID = login, Password = password }.ConnectionString;
    }

    [SkippableFact]
    public async Task RankNone_WritesNoRank() {
        var db = await _server.CreateDatabaseAsync();

        await MigrationRunner.ApplyAsync(db, null, Users(SensitivityRank.None));

        if (_server.HasNativeClassification) {
            var classification = Assert.Single(await Sql.ClassificationsAsync(db));
            Assert.Equal("PII", classification.Label);
            Assert.Contains(classification.Rank, new[] { null, "NONE" });
        }

        Assert.Equal(
            new[] { "DataClassification:InformationType", "DataClassification:Label" },
            (await Sql.ExtendedPropertiesAsync(db)).Select(p => p.Name));
    }

    [SkippableFact]
    public async Task SeveralOperations_InOneBatch() {
        var db = await _server.CreateDatabaseAsync();

        await MigrationRunner.ApplyAsOneBatchAsync(db, mb => mb.Entity<Person>(b => {
            b.ToTable("Users");
            b.Property(p => p.Value).HasDataClassification("PII", "Email", SensitivityRank.High);
            b.Property(p => p.Name).HasDataClassification("PII", "Name", SensitivityRank.Low);
        }));

        await AssertNativeAsync(
            db,
            new Classification("dbo", "Users", "Name", "PII", "Name", "LOW"),
            new Classification("dbo", "Users", "Value", "PII", "Email", "HIGH"));
        Assert.Equal(
            Properties("dbo", "Users", "Name", "PII", "Name", "Low")
                .Concat(Properties("dbo", "Users", "Value", "PII", "Email", "High")),
            await Sql.ExtendedPropertiesAsync(db));
    }

    /// <summary>
    /// Compares the native classification of a database. SQL Server 2017 has none: there, a migration must
    /// succeed without it and write the extended properties, which every test checks too.
    /// </summary>
    private async Task AssertNativeAsync(string db, params Classification[] expected) {
        if (_server.HasNativeClassification)
            Assert.Equal(expected, await Sql.ClassificationsAsync(db));
    }

    private static Action<ModelBuilder> Users(SensitivityRank? rank, string table = "Users", string column = "Email")
        => mb => mb.Entity<Person>(b => {
            b.ToTable(table);
            var property = b.Property(p => p.Value).HasColumnName(column).HasMaxLength(200);
            if (rank is not null)
                property.HasDataClassification("PII", "Email", rank.Value);
        });

    private static Action<ModelBuilder> Computed(string sql)
        => mb => mb.Entity<Person>(b => {
            b.ToTable("Users");
            b.Property<string>("Display")
                .HasComputedColumnSql(sql)
                .HasDataClassification("PII", "Name", SensitivityRank.High);
        });

    private static ExtendedProperty[] Properties(
        string schema, string table, string column, string label, string informationType, string rank)
        => new[] {
            new ExtendedProperty(schema, table, column, "DataClassification:InformationType", informationType),
            new ExtendedProperty(schema, table, column, "DataClassification:Label", label),
            new ExtendedProperty(schema, table, column, "DataClassification:Rank", rank)
        };

    private class Person {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Value { get; set; } = "";
    }

    private class Alpha : Person {
        public string? Note { get; set; }
    }

    private class Beta : Person {
        public string? Note { get; set; }
    }
}
