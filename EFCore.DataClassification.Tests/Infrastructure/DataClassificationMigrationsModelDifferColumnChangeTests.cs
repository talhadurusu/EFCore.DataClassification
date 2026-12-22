using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace EFCore.DataClassification.Tests.Infrastructure;

/// <summary>
/// Column rebuilds, shared (TPH) columns and combined table/column renames.
/// </summary>
public class DataClassificationMigrationsModelDifferColumnChangeTests {
    private const string Cs = "Server=.;Database=Dummy;Trusted_Connection=True;TrustServerCertificate=True";

    #region Computed column rebuild

    [Fact]
    public void ComputedSqlChanged_UnchangedClassification_RewritesAroundAlterColumn() {
        var operations = Diff(
            mb => ConfigureComputed(mb, "[FirstName]", stored: false),
            mb => ConfigureComputed(mb, "[FirstName] + N'!'", stored: false));

        AssertRewrittenAroundAlter(operations);
    }

    [Fact]
    public void IsStoredChanged_UnchangedClassification_RewritesAroundAlterColumn() {
        var operations = Diff(
            mb => ConfigureComputed(mb, "[FirstName]", stored: false),
            mb => ConfigureComputed(mb, "[FirstName]", stored: true));

        AssertRewrittenAroundAlter(operations);
    }

    [Fact]
    public void TypeAndNullabilityChanged_UnchangedClassification_EmitsNoClassificationOperations() {
        var operations = Diff(
            mb => mb.Entity<Person>().Property(p => p.FirstName)
                .IsRequired().HasMaxLength(50)
                .HasDataClassification("PII", "Name", SensitivityRank.High),
            mb => mb.Entity<Person>().Property(p => p.FirstName)
                .IsRequired(false).HasMaxLength(100)
                .HasDataClassification("PII", "Name", SensitivityRank.High));

        Assert.Single(operations.OfType<AlterColumnOperation>());
        Assert.Empty(operations.OfType<CreateDataClassificationOperation>());
        Assert.Empty(operations.OfType<RemoveDataClassificationOperation>());
    }

    private static void ConfigureComputed(ModelBuilder mb, string sql, bool stored)
        => mb.Entity<Person>().Property<string>("Display")
            .HasComputedColumnSql(sql, stored)
            .HasDataClassification("PII", "Name", SensitivityRank.High);

    private static void AssertRewrittenAroundAlter(List<MigrationOperation> operations) {
        var alter = Assert.Single(operations.OfType<AlterColumnOperation>());
        var remove = Assert.Single(operations.OfType<RemoveDataClassificationOperation>());
        var create = Assert.Single(operations.OfType<CreateDataClassificationOperation>());

        Assert.Equal("Display", remove.Column);
        Assert.True(operations.IndexOf(remove) < operations.IndexOf(alter));
        Assert.Equal("Display", create.Column);
        Assert.Equal("High", create.Rank);
        Assert.True(operations.IndexOf(alter) < operations.IndexOf(create));
    }

    #endregion

    #region Shared TPH column

    [Fact]
    public void SharedColumn_OnlyFirstSiblingClassified_UsesItsClassification() {
        var create = CreateForSharedColumn(SensitivityRank.High, null);

        Assert.Equal("Alpha", create.Label);
        Assert.Equal("High", create.Rank);
    }

    [Fact]
    public void SharedColumn_OnlySecondSiblingClassified_UsesItsClassification() {
        var create = CreateForSharedColumn(null, SensitivityRank.High);

        Assert.Equal("Beta", create.Label);
        Assert.Equal("High", create.Rank);
    }

    [Theory]
    [InlineData(SensitivityRank.Low, SensitivityRank.Critical, "Beta")]
    [InlineData(SensitivityRank.Critical, SensitivityRank.Low, "Alpha")]
    [InlineData("Bogus", SensitivityRank.Low, "Beta")]
    [InlineData(SensitivityRank.Low, "Bogus", "Alpha")]
    [InlineData("medium", SensitivityRank.High, "Beta")]
    [InlineData(SensitivityRank.High, SensitivityRank.High, "Alpha")]
    public void SharedColumn_BothSiblingsClassified_UsesHighestRank(object alphaRank, object betaRank, string expectedLabel) {
        var create = CreateForSharedColumn(alphaRank, betaRank);

        Assert.Equal(expectedLabel, create.Label);
    }

    private static CreateDataClassificationOperation CreateForSharedColumn(object? alphaRank, object? betaRank) {
        var operations = Diff(null, mb => {
            mb.Entity<Person>();
            var alpha = mb.Entity<Alpha>().Property(a => a.Note).HasColumnName("Note");
            var beta = mb.Entity<Beta>().Property(b => b.Note).HasColumnName("Note");

            if (alphaRank is not null)
                alpha.HasAnnotation(DataClassificationConstants.Label, "Alpha")
                    .HasAnnotation(DataClassificationConstants.Rank, alphaRank);
            if (betaRank is not null)
                beta.HasAnnotation(DataClassificationConstants.Label, "Beta")
                    .HasAnnotation(DataClassificationConstants.Rank, betaRank);
        });

        return Assert.Single(operations.OfType<CreateDataClassificationOperation>());
    }

    #endregion

    #region Table and column renamed together

    [Theory]
    [InlineData(null)]
    [InlineData("crm")]
    public void TableAndColumnRenamed_ClassificationChanged_RemovesFromRenamedTable(string? newSchema) {
        var operations = Diff(
            mb => ConfigureSource(mb),
            mb => ConfigureTarget(mb, newSchema, SensitivityRank.Critical));

        var rename = AssertRemovedBetweenRenames(operations, newSchema);
        var create = Assert.Single(operations.OfType<CreateDataClassificationOperation>());
        Assert.Equal("Critical", create.Rank);
        Assert.True(operations.IndexOf(rename) < operations.IndexOf(create));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("crm")]
    public void TableAndColumnRenamed_ClassificationRemoved_RemovesFromRenamedTable(string? newSchema) {
        var operations = Diff(
            mb => ConfigureSource(mb),
            mb => ConfigureTarget(mb, newSchema, null));

        AssertRemovedBetweenRenames(operations, newSchema);
        Assert.Empty(operations.OfType<CreateDataClassificationOperation>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("crm")]
    public void TableAndColumnRenamed_ClassificationUnchanged_RemovesFromRenamedTable(string? newSchema) {
        var operations = Diff(
            mb => ConfigureSource(mb),
            mb => ConfigureTarget(mb, newSchema, SensitivityRank.High));

        var rename = AssertRemovedBetweenRenames(operations, newSchema);
        var create = Assert.Single(operations.OfType<CreateDataClassificationOperation>());
        Assert.Equal("Accounts", create.Table);
        Assert.Equal("EmailAddress", create.Column);
        Assert.True(operations.IndexOf(rename) < operations.IndexOf(create));
    }

    private static void ConfigureSource(ModelBuilder mb)
        => mb.Entity<Person>(b => {
            b.ToTable("Users");
            b.Property(p => p.FirstName)
                .HasColumnName("Email")
                .HasDataClassification("PII", "Email", SensitivityRank.High);
        });

    private static void ConfigureTarget(ModelBuilder mb, string? schema, SensitivityRank? rank)
        => mb.Entity<Person>(b => {
            b.ToTable("Accounts", schema);
            var property = b.Property(p => p.FirstName).HasColumnName("EmailAddress");
            if (rank is not null)
                property.HasDataClassification("PII", "Email", rank.Value);
        });

    private static RenameColumnOperation AssertRemovedBetweenRenames(List<MigrationOperation> operations, string? newSchema) {
        var renameTable = Assert.Single(operations.OfType<RenameTableOperation>());
        var renameColumn = Assert.Single(operations.OfType<RenameColumnOperation>());
        var remove = Assert.Single(operations.OfType<RemoveDataClassificationOperation>());

        Assert.Equal("Accounts", remove.Table);
        Assert.Equal(newSchema, remove.Schema);
        Assert.Equal("Email", remove.Column);
        Assert.True(operations.IndexOf(renameTable) < operations.IndexOf(remove));
        Assert.True(operations.IndexOf(remove) < operations.IndexOf(renameColumn));

        return renameColumn;
    }

    #endregion

    #region Unqualified and dbo tables with the same name

    [Fact]
    public void UnqualifiedAndDboTables_AreNotTreatedAsTheSameTable() {
        var operations = Diff(
            mb => ConfigureTwoSchemas(mb, "Email"),
            mb => ConfigureTwoSchemas(mb, "EmailAddress"));

        foreach (var schema in new[] { null, "dbo" }) {
            var remove = Assert.Single(operations.OfType<RemoveDataClassificationOperation>(), o => o.Schema == schema);
            var rename = Assert.Single(operations.OfType<RenameColumnOperation>(), o => o.Schema == schema);
            var create = Assert.Single(operations.OfType<CreateDataClassificationOperation>(), o => o.Schema == schema);

            Assert.True(operations.IndexOf(remove) < operations.IndexOf(rename));
            Assert.True(operations.IndexOf(rename) < operations.IndexOf(create));
        }
    }

    private static void ConfigureTwoSchemas(ModelBuilder mb, string column) {
        mb.Entity<Person>(b => {
            b.ToTable("Users");
            b.Property(p => p.FirstName).HasColumnName(column)
                .HasDataClassification("PII", "Email", SensitivityRank.High);
        });
        mb.Entity<Contact>(b => {
            b.ToTable("Users", "dbo");
            b.Property(p => p.Email).HasColumnName(column)
                .HasDataClassification("PII", "Email", SensitivityRank.High);
        });
    }

    #endregion

    #region Helpers and test models

    private static List<MigrationOperation> Diff(Action<ModelBuilder>? source, Action<ModelBuilder> target) {
        using var targetContext = CreateContext(target);
        using var sourceContext = source is null ? null : CreateContext(source);

        var differ = targetContext.GetService<IMigrationsModelDiffer>();

        return differ.GetDifferences(
            sourceContext?.GetService<IDesignTimeModel>().Model.GetRelationalModel(),
            targetContext.GetService<IDesignTimeModel>().Model.GetRelationalModel()).ToList();
    }

    private static ModelContext CreateContext(Action<ModelBuilder> configure) {
        var builder = new DbContextOptionsBuilder<ModelContext>();
        builder
            .UseSqlServer(Cs)
            .UseDataClassificationSqlServer()
            .ReplaceService<IModelCacheKeyFactory, PerInstanceModelCacheKeyFactory>();

        return new ModelContext(builder.Options, configure);
    }

    private sealed class ModelContext : DbContext {
        private readonly Action<ModelBuilder> _configure;

        public ModelContext(DbContextOptions<ModelContext> options, Action<ModelBuilder> configure) : base(options)
            => _configure = configure;

        protected override void OnModelCreating(ModelBuilder modelBuilder) => _configure(modelBuilder);
    }

    private sealed class PerInstanceModelCacheKeyFactory : IModelCacheKeyFactory {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    private class Person {
        public int Id { get; set; }
        public string FirstName { get; set; } = "";
    }

    private class Contact {
        public int Id { get; set; }
        public string Email { get; set; } = "";
    }

    private class Alpha : Person {
        public string? Note { get; set; }
    }

    private class Beta : Person {
        public string? Note { get; set; }
    }

    #endregion
}
