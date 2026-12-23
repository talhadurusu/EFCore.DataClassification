using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Infrastructure;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Tests.Metadata;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.Tests.Drift;

/// <summary>
/// Comparison of the model with what was read from a database.
/// </summary>
public class DataClassificationDriftComparerTests {
    private static readonly DataClassificationValues Expected = new("PII", "Email", "High");
    private static readonly DataClassificationValues Stored = new("PII", "Email", "HIGH");

    private static readonly ModelTable[] Model = {
        new("dbo", "Users", new ModelColumn[] { new("Id", null), new("Email", Expected) })
    };

    [Fact]
    public void MatchingDatabase_HasNoDrift_IgnoringRankAndIdentifierCase() {
        var report = Compare(Model, Database(
            Columns("DBO", "users", "id", "EMAIL"),
            Classified("DBO", "users", "EMAIL", Stored, Expected)));

        Assert.False(report.HasDrift);
        Assert.Empty(report.Items);
        Assert.Equal("No data classification drift.", report.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingClassification_IsReportedForEachSourceSeparately(bool nativeIsMissing) {
        var report = Compare(Model, Database(
            Columns("dbo", "Users", "Id", "Email"),
            nativeIsMissing
                ? Classified("dbo", "Users", "Email", null, Expected)
                : Classified("dbo", "Users", "Email", Stored, null)));

        Assert.Equal(
            new DataClassificationDriftItem(
                DataClassificationDriftKind.Missing,
                nativeIsMissing ? DataClassificationSource.Native : DataClassificationSource.ExtendedProperties,
                "dbo", "Users", "Email", Expected, null),
            Assert.Single(report.Items));
        Assert.True(report.HasDrift);
    }

    [Theory]
    [InlineData("Other", "Email", "HIGH", "Label")]
    [InlineData("pii", "Email", "HIGH", "Label")]
    [InlineData("PII", "Phone", "HIGH", "InformationType")]
    [InlineData("PII", "Email", "LOW", "Rank")]
    [InlineData("PII", "Email", null, "Rank")]
    [InlineData(null, null, "HIGH", "Label,InformationType")]
    public void ChangedValues_NameTheFieldsThatDiffer(string? label, string? type, string? rank, string fields) {
        var actual = new DataClassificationValues(label, type, rank);

        var report = Compare(Model, Database(
            Columns("dbo", "Users", "Id", "Email"),
            Classified("dbo", "Users", "Email", actual, Expected)));

        var item = Assert.Single(report.Items);
        Assert.Equal(DataClassificationDriftKind.Changed, item.Kind);
        Assert.Equal(DataClassificationSource.Native, item.Source);
        Assert.Equal(Expected, item.Expected);
        Assert.Equal(actual, item.Actual);
        Assert.Equal(fields.Split(','), item.ChangedFields);
    }

    [Fact]
    public void ComputedColumn_IsComparedByExtendedPropertiesOnly() {
        var columns = new List<DatabaseColumn> { new("dbo", "Users", "Id"), new("dbo", "Users", "Email", IsComputed: true) };

        var written = Compare(Model, Database(columns, Classified("dbo", "Users", "Email", null, Expected)));
        var missing = Compare(Model, Database(columns, new()));

        Assert.Empty(written.Items);
        Assert.Equal(new[] { "Missing ExtendedProperties dbo.Users.Email" }, missing.Items.Select(Short));
    }

    [Fact]
    public void ToString_ShowsExpectedAndActualOfAChangedField() {
        var report = Compare(Model, Database(
            Columns("dbo", "Users", "Id", "Email"),
            Classified("dbo", "Users", "Email", Stored, new DataClassificationValues("PII", "Email", "Low"))));

        Assert.Contains(
            "- Changed (ExtendedProperties) dbo.Users.Email: Rank expected 'High', actual 'Low'", report.ToString());
    }

    [Fact]
    public void UnexpectedClassification_IsReportedForModelTablesOnly_UnlessAllAreIncluded() {
        var database = Database(
            Columns("dbo", "Users", "Id", "Email").Concat(Columns("dbo", "Legacy", "Secret")).ToList(),
            Classified("dbo", "Users", "Email", Stored, Expected)
                .Concat(Classified("dbo", "Users", "Id", Stored, null))
                .Concat(Classified("dbo", "Legacy", "Secret", null, Expected))
                .ToList());

        var modelOnly = Compare(Model, database);
        var all = DataClassificationDriftComparer.Compare(Model, database, includeAllTables: true);

        Assert.Equal(
            new[] { "Unexpected Native dbo.Users.Id" }, modelOnly.Items.Select(Short));
        Assert.Equal(
            new[] { "Unexpected ExtendedProperties dbo.Legacy.Secret", "Unexpected Native dbo.Users.Id" },
            all.Items.Select(Short));
        Assert.Equal(Stored, modelOnly.Items[0].Actual);
        Assert.Null(modelOnly.Items[0].Expected);
    }

    [Fact]
    public void MissingTablesAndColumns_AreReportedOnce() {
        var model = new ModelTable[] {
            new("dbo", "Users", new ModelColumn[] { new("Id", null), new("Email", Expected), new("Name", null) }),
            new("dbo", "Orders", new ModelColumn[] { new("Id", null), new("Total", Expected) })
        };

        var report = Compare(model, Database(Columns("dbo", "Users", "Id"), new()));

        Assert.Equal(
            new[] { "MissingTable  dbo.Orders.", "MissingColumn  dbo.Users.Email", "MissingColumn  dbo.Users.Name" },
            report.Items.Select(Short));
    }

    [Theory]
    [InlineData("app", "app", "app")]
    [InlineData("app", "dbo", "dbo")]
    [InlineData("app", "other", "app")]
    public void TableWithoutSchema_IsResolvedLikeSqlServerDoes(string defaultSchema, string existing, string expected) {
        var model = new ModelTable[] { new(null, "Users", new ModelColumn[] { new("Email", Expected) }) };

        var report = Compare(model, new DatabaseSnapshot(
            defaultSchema, true, Columns(existing, "Users", "Email"), new List<DatabaseColumnClassification>()));

        Assert.All(report.Items, item => Assert.Equal(expected, item.Schema));
        Assert.Equal(
            existing == "other"
                ? new[] { DataClassificationDriftKind.MissingTable }
                : new[] { DataClassificationDriftKind.Missing, DataClassificationDriftKind.Missing },
            report.Items.Select(i => i.Kind));
    }

    [Fact]
    public void TableWithoutSchema_PrefersTheDefaultSchemaOverDbo() {
        var model = new ModelTable[] { new(null, "Users", new ModelColumn[] { new("Email", Expected) }) };
        var database = new DatabaseSnapshot(
            "app", true,
            Columns("app", "Users", "Email").Concat(Columns("dbo", "Users", "Email")).ToList(),
            Classified("app", "Users", "Email", Stored, Expected));

        Assert.False(Compare(model, database).HasDrift);
    }

    [Fact]
    public void ServerWithoutNativeClassification_ComparesExtendedPropertiesOnly_AndSaysSo() {
        var database = new DatabaseSnapshot(
            "dbo", false, Columns("dbo", "Users", "Id", "Email"), new List<DatabaseColumnClassification>());

        var report = Compare(Model, database);

        Assert.False(report.NativeClassificationSupported);
        Assert.Equal(new[] { "Missing ExtendedProperties dbo.Users.Email" }, report.Items.Select(Short));
        Assert.Contains("only extended properties were compared", report.ToString());
    }

    [Fact]
    public void ModelTables_HoldWhatAMigrationWrites() {
        var model = TestModel.Build(mb => mb.Entity<Person>(b => {
            b.ToTable("People");
            b.Property(p => p.Name).HasDataClassification(" PII ", "", SensitivityRank.None);
            b.Property(p => p.Note).HasDataClassification("", "", SensitivityRank.None);
        }));

        var table = Assert.Single(DataClassificationDriftComparer.GetTables(model.GetRelationalModel()));

        Assert.Equal((null, "People"), (table.Schema, table.Name));
        Assert.Equal(
            new ModelColumn[] { new("Id", null), new("Name", new("PII", null, null)), new("Note", null) },
            table.Columns.OrderBy(c => c.Name, StringComparer.Ordinal));
    }

    [Fact]
    public void ModelTables_UseTheHighestRankOfASharedColumn() {
        var model = TestModel.Build(mb => {
            mb.Entity<Person>();
            mb.Entity<Alpha>().Property(a => a.Shared).HasColumnName("Shared")
                .HasDataClassification("Low", "x", SensitivityRank.Low);
            mb.Entity<Beta>().Property(b => b.Shared).HasColumnName("Shared")
                .HasDataClassification("Top", "y", SensitivityRank.Critical);
        });

        var table = Assert.Single(DataClassificationDriftComparer.GetTables(model.GetRelationalModel()));

        Assert.Equal(
            new DataClassificationValues("Top", "y", "Critical"),
            table.Columns.Single(c => c.Name == "Shared").Values);
    }

    private static string Short(DataClassificationDriftItem item)
        => $"{item.Kind} {item.Source} {item.Schema}.{item.Table}.{item.Column}";

    private static DataClassificationDriftReport Compare(IReadOnlyList<ModelTable> model, DatabaseSnapshot database)
        => DataClassificationDriftComparer.Compare(model, database, includeAllTables: false);

    private static DatabaseSnapshot Database(
        List<DatabaseColumn> columns, List<DatabaseColumnClassification> classifications)
        => new("dbo", true, columns, classifications);

    private static List<DatabaseColumn> Columns(string schema, string table, params string[] columns)
        => columns.Select(c => new DatabaseColumn(schema, table, c)).ToList();

    private static List<DatabaseColumnClassification> Classified(
        string schema, string table, string column,
        DataClassificationValues? native, DataClassificationValues? extended)
        => new() { new(schema, table, column, native, extended) };

    private class Person {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Note { get; set; } = "";
    }

    private class Alpha : Person {
        public string? Shared { get; set; }
    }

    private class Beta : Person {
        public string? Shared { get; set; }
    }
}
