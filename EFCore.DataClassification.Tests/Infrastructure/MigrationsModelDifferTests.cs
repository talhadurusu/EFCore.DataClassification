using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Operations;
using EFCore.DataClassification.Tests.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace EFCore.DataClassification.Tests.Infrastructure;

/// <summary>
/// Critical tests for DataClassificationMigrationsModelDiffer
/// These tests catch bugs related to AlterColumn operations and classification changes
/// </summary>
public class MigrationsModelDifferTests
{
    #region Test Models

    private class TestUser
    {
        public int Id { get; set; }
        public int? AdminId { get; set; }
        public string Email { get; set; } = "";
    }

    #endregion

    /// <summary>
    /// CRITICAL TEST #1: a column changes from NULL to NOT NULL and gets a classification
    /// in the same migration.
    /// </summary>
    [Fact]
    public void AlterColumnWithNewClassification_CreatesClassificationAfterAlter()
    {
        var operations = Diff(
            mb => mb.Entity<TestUser>(),
            mb => mb.Entity<TestUser>().Property(u => u.AdminId)
                .IsRequired()
                .HasDataClassification("Internal", "Admin Reference", SensitivityRank.Medium));

        var alter = Assert.Single(operations.OfType<AlterColumnOperation>());
        var create = Assert.Single(operations.OfType<CreateDataClassificationOperation>());
        Assert.Equal("AdminId", create.Column);
        Assert.Equal("Internal", create.Label);
        Assert.Equal("Admin Reference", create.InformationType);
        Assert.Equal("Medium", create.Rank);
        Assert.True(operations.IndexOf(alter) < operations.IndexOf(create));
    }

    /// <summary>
    /// CRITICAL TEST #2: only the rank of an existing classification changes.
    /// </summary>
    [Fact]
    public void RankChanged_RemovesThenCreatesWithNewRank()
    {
        var operations = Diff(
            mb => ClassifyEmail(mb, SensitivityRank.Low),
            mb => ClassifyEmail(mb, SensitivityRank.High));

        Assert.Collection(operations,
            o => Assert.Equal("Email", Assert.IsType<RemoveDataClassificationOperation>(o).Column),
            o => Assert.Equal("High", Assert.IsType<CreateDataClassificationOperation>(o).Rank));
    }

    /// <summary>
    /// TEST #3: an existing column gets a classification.
    /// </summary>
    [Fact]
    public void ClassificationAddedToExistingColumn_CreatesOnly()
    {
        var operations = Diff(
            mb => mb.Entity<TestUser>(),
            mb => ClassifyEmail(mb, SensitivityRank.Low));

        var create = Assert.IsType<CreateDataClassificationOperation>(Assert.Single(operations));
        Assert.Equal("Email", create.Column);
        Assert.Equal("Low", create.Rank);
    }

    /// <summary>
    /// TEST #4: the classification of an existing column is taken away.
    /// </summary>
    [Fact]
    public void ClassificationRemoved_RemovesOnly()
    {
        var operations = Diff(
            mb => ClassifyEmail(mb, SensitivityRank.Low),
            mb => mb.Entity<TestUser>());

        var remove = Assert.IsType<RemoveDataClassificationOperation>(Assert.Single(operations));
        Assert.Equal("Email", remove.Column);
    }

    #region Helpers

    private static void ClassifyEmail(ModelBuilder modelBuilder, SensitivityRank rank)
        => modelBuilder.Entity<TestUser>().Property(u => u.Email)
            .HasDataClassification("Confidential", "Email Address", rank);

    private static List<MigrationOperation> Diff(Action<ModelBuilder> source, Action<ModelBuilder> target)
    {
        var sourceModel = TestModel.Build(source).GetRelationalModel();
        var targetModel = TestModel.Build(target).GetRelationalModel();

        var options = new DbContextOptionsBuilder()
            .UseSqlServer("Server=.;Database=Dummy;Trusted_Connection=True;TrustServerCertificate=True")
            .UseDataClassificationSqlServer()
            .Options;
        using var context = new DbContext(options);

        return context.GetService<IMigrationsModelDiffer>().GetDifferences(sourceModel, targetModel).ToList();
    }

    #endregion
}
