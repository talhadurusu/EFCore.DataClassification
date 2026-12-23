using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Operations;
using EFCore.DataClassification.Tests.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace EFCore.DataClassification.Tests.Infrastructure;

/// <summary>
/// Classification of the columns of EF Core complex types.
/// </summary>
public class ComplexTypeClassificationTests {
    private const string Cs = "Server=.;Database=Dummy;Trusted_Connection=True;TrustServerCertificate=True";

    [Fact]
    public void Attributes_OnNestedComplexProperties_AreWrittenWithTheTable() {
        var operations = Diff(null, mb => mb.Entity<Person>().ComplexProperty(p => p.Home));

        Assert.Equal(
            new[] { "Home_Geo_Latitude|Location|Coordinates|Low", "Home_Street|Contact|Home Address|High" },
            Creates(operations));
    }

    [Fact]
    public void Attributes_AreApplied_ByUseDataClassification_WithoutTheSqlServerExtension() {
        // A ModelBuilder without conventions: nothing but the call below reads the attributes.
        var builder = new ModelBuilder();
        builder.Entity<Person>().ComplexProperty(p => p.Home, home => {
            home.Property(a => a.Street);
            home.ComplexProperty(a => a.Geo, geo => geo.Property(g => g.Latitude));
        });

        builder.UseDataClassification();

        var home = builder.Model.FindEntityType(typeof(Person))!.FindComplexProperty("Home")!.ComplexType;
        Assert.Equal("Contact", home.FindProperty("Street")!.FindAnnotation(DataClassificationConstants.Label)?.Value);
        Assert.Equal("Location", home.FindComplexProperty("Geo")!.ComplexType.FindProperty("Latitude")!
            .FindAnnotation(DataClassificationConstants.Label)?.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fluent_OnComplexProperty_WinsOverAttribute(bool useDataClassificationFirst) {
        var operations = Diff(null, mb => {
            mb.Entity<Person>().ComplexProperty(p => p.Home);
            if (useDataClassificationFirst)
                mb.UseDataClassification();
            mb.Entity<Person>().ComplexProperty(p => p.Home, home => home.Property(a => a.Street)
                .HasDataClassification("Secret", "Street", SensitivityRank.Critical));
            if (!useDataClassificationFirst)
                mb.UseDataClassification();
        });

        Assert.Contains("Home_Street|Secret|Street|Critical", Creates(operations));
    }

    [Fact]
    public void Fluent_OnComplexProperty_ValidatesAndNamesTheFullPath() {
        var exception = Assert.Throws<DataClassificationException>(() => Diff(null, mb =>
            mb.Entity<Person>().ComplexProperty(p => p.Home, home => home.Property(a => a.City)
                .HasDataClassification(new string('x', 129), "City", SensitivityRank.Low))));

        Assert.Contains("Person.Home.City", exception.Message);
        Assert.Contains("too long", exception.Message);
    }

    [Fact]
    public void ClassificationAdded_ToExistingComplexColumn() {
        var operations = Diff(
            mb => Plain(mb, null),
            mb => Plain(mb, "PII"));

        Assert.Equal(new[] { "Note_Text|PII|Note|Low" }, Creates(operations));
        Assert.Empty(operations.OfType<RemoveDataClassificationOperation>());
    }

    [Fact]
    public void ClassificationChanged_OnComplexColumn_IsRewritten() {
        var operations = Diff(mb => Plain(mb, "Old"), mb => Plain(mb, "New"));

        Assert.Equal("Note_Text", Assert.Single(operations.OfType<RemoveDataClassificationOperation>()).Column);
        Assert.Equal(new[] { "Note_Text|New|Note|Low" }, Creates(operations));
    }

    [Fact]
    public void ClassificationRemoved_FromComplexColumn() {
        var operations = Diff(mb => Plain(mb, "PII"), mb => Plain(mb, null));

        Assert.Equal("Note_Text", Assert.Single(operations.OfType<RemoveDataClassificationOperation>()).Column);
        Assert.Empty(Creates(operations));
    }

    [Fact]
    public void ComplexColumnRenamed_MovesTheClassification() {
        var operations = Diff(mb => Plain(mb, "PII"), mb => Plain(mb, "PII", "Memo"));

        var rename = Assert.Single(operations.OfType<RenameColumnOperation>());
        var remove = Assert.Single(operations.OfType<RemoveDataClassificationOperation>());
        var create = Assert.Single(operations.OfType<CreateDataClassificationOperation>());
        Assert.Equal("Note_Text", remove.Column);
        Assert.Equal("Memo", create.Column);
        Assert.True(operations.IndexOf(remove) < operations.IndexOf(rename));
        Assert.True(operations.IndexOf(rename) < operations.IndexOf(create));
    }

    [Fact]
    public void ComplexTypeMappedToJson_ProducesNoClassificationSql() {
        var operations = Diff(null, mb => mb.Entity<Person>().ComplexProperty(p => p.Home, home => home.ToJson()));

        Assert.Contains(operations.OfType<CreateTableOperation>().Single().Columns, c => c.Name == "Home");
        Assert.Empty(operations.OfType<CreateDataClassificationOperation>());
    }

    [Fact]
    public void OwnedTypeMappedToJson_ProducesNoClassificationSql() {
        var operations = Diff(null, mb => mb.Entity<Person>().OwnsOne(p => p.Home, home => {
            home.ToJson();
            home.OwnsOne(a => a.Geo);
        }));

        Assert.Contains(operations.OfType<CreateTableOperation>().Single().Columns, c => c.Name == "Home");
        Assert.Empty(operations.OfType<CreateDataClassificationOperation>());
    }

    [Fact]
    public void MovingAClassifiedComplexTypeToJson_RemovesTheOldColumnMetadata() {
        var operations = Diff(
            mb => mb.Entity<Person>().ComplexProperty(p => p.Home),
            mb => mb.Entity<Person>().ComplexProperty(p => p.Home, home => home.ToJson()));

        Assert.Equal(
            new[] { "Home_Geo_Latitude", "Home_Street" },
            operations.OfType<RemoveDataClassificationOperation>().Select(o => o.Column).Order());
        Assert.Empty(operations.OfType<CreateDataClassificationOperation>());
    }

    private static void Plain(ModelBuilder mb, string? label, string column = "Note_Text")
        => mb.Entity<Person>().ComplexProperty(p => p.Note, note => {
            var property = note.Property(n => n.Text).HasColumnName(column);
            if (label is not null)
                property.HasDataClassification(label, "Note", SensitivityRank.Low);
        });

    private static string[] Creates(IEnumerable<MigrationOperation> operations)
        => operations.OfType<CreateDataClassificationOperation>()
            .Select(o => $"{o.Column}|{o.Label}|{o.InformationType}|{o.Rank}")
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static List<MigrationOperation> Diff(Action<ModelBuilder>? source, Action<ModelBuilder> target) {
        var options = new DbContextOptionsBuilder()
            .UseSqlServer(Cs)
            .UseDataClassificationSqlServer()
            .Options;
        using var context = new DbContext(options);

        return context.GetService<IMigrationsModelDiffer>()
            .GetDifferences(
                source is null ? null : Relational(source),
                Relational(target))
            .ToList();

        // Home and Note are ignored unless the test configures them.
        static IRelationalModel Relational(Action<ModelBuilder> configure)
            => TestModel.Build(mb => {
                mb.Entity<Person>().Ignore(p => p.Home).Ignore(p => p.Note);
                configure(mb);
            }).GetRelationalModel();
    }

    private class Person {
        public int Id { get; set; }
        public Address Home { get; set; } = new();
        public Memo Note { get; set; } = new();
    }

    private class Address {
        [DataClassification("Contact", "Home Address", SensitivityRank.High)]
        public string Street { get; set; } = "";

        public string City { get; set; } = "";
        public Geo Geo { get; set; } = new();
    }

    private class Geo {
        [DataClassification("Location", "Coordinates", SensitivityRank.Low)]
        public string Latitude { get; set; } = "";
    }

    private class Memo {
        public string Text { get; set; } = "";
    }
}
