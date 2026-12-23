using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace EFCore.DataClassification.Tests.SqlGenerator;

public class DataClassificationSqlSyntaxTests {
    public static TheoryData<string?, string, string> Names() {
        var data = new TheoryData<string?, string, string>();
        foreach (var schema in new[] { null, "sales", "o'neil.[x]" }) {
            data.Add(schema, "Users", "Email");
            data.Add(schema, "O'Brien \"Q\"", "E'mail");
            data.Add(schema, "My.Table", "a.b");
            data.Add(schema, "a]b[c", "d]e[f");
            data.Add(schema, "Kullanıcılar 用户", "Şifre");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void CreateAndRemove_ProduceValidTSql(string? schema, string table, string column) {
        var sql = Generate(
            Create(schema, table, column, "L'abel \"é\"", "Type ]", "High"),
            new RemoveDataClassificationOperation { Schema = schema, Table = table, Column = column });

        Assert.Equal(2, TSqlScript.AssertValid(sql).Count);
        TSqlScript.AssertUniqueVariables(sql);
    }

    [Theory]
    [InlineData(null, "Label", null, null)]
    [InlineData(null, null, "Type", null)]
    [InlineData(null, null, null, "Low")]
    [InlineData("sales", "Label", null, null)]
    [InlineData("sales", null, "Type", null)]
    [InlineData("sales", null, null, "Critical")]
    public void PartialClassification_ProducesValidTSql(string? schema, string? label, string? informationType, string? rank) {
        var sql = Generate(Create(schema, "Users", "Email", label, informationType, rank));

        Assert.Single(TSqlScript.AssertValid(sql));
    }

    [Fact]
    public void SeveralOperations_DeclareUniqueVariables() {
        var sql = Generate(
            Create(null, "Users", "Email", "a", "b", "Low"),
            Create(null, "Users", "Phone", "a", "b", "Low"),
            new RemoveDataClassificationOperation { Table = "Users", Column = "Email" },
            new RemoveDataClassificationOperation { Table = "Users", Column = "Phone" });

        TSqlScript.AssertValid(sql);
        TSqlScript.AssertUniqueVariables(sql);
    }

    [Fact]
    public void WithoutSchema_ResolvesTheSchemaOfTheTableAtRunTime() {
        var sql = Generate(
            Create(null, "Users", "Email", "a", "b", "Low"),
            new RemoveDataClassificationOperation { Table = "Users", Column = "Email" });

        Assert.DoesNotContain("dbo", sql);
        Assert.Contains("AS sysname;", sql);
        Assert.Contains("= ISNULL(OBJECT_SCHEMA_NAME(OBJECT_ID(N'[Users]')), SCHEMA_NAME());", sql);
        Assert.All(TSqlScript.AssertValid(sql), s => Assert.Contains("[runtime].[Users].[Email]", s));
    }

    [Fact]
    public void WithSchema_StaysALiteral() {
        var sql = Generate(
            Create("sales", "Users", "Email", "a", "b", "Low"),
            new RemoveDataClassificationOperation { Schema = "sales", Table = "Users", Column = "Email" });

        Assert.DoesNotContain("SCHEMA_NAME()", sql);
        Assert.Contains("@level0name = N'sales'", sql);
    }

    [Theory]
    [InlineData("sales", "OBJECT_ID(N'[sales].[Users]')")]
    [InlineData(null, "OBJECT_ID(@__dc_object")]
    public void Create_SkipsNativeClassificationOfComputedColumns(string? schema, string objectId) {
        var sql = Generate(Create(schema, "Users", "E'mail", "a", "b", "Low"));

        var guard = Assert.Single(sql.Split('\n'), line => line.Contains("SERVERPROPERTY('EngineEdition')"));
        Assert.Matches(@"^IF \(.+ OR .+\) AND ISNULL\(COLUMNPROPERTY\(", guard.Trim());
        Assert.Contains(objectId, guard);
        Assert.EndsWith("N'E''mail', 'IsComputed'), 0) = 0", guard.Trim());
        TSqlScript.AssertValid(sql);
    }

    [Fact]
    public void Remove_DelimitsTheObjectName() {
        var sql = Generate(new RemoveDataClassificationOperation { Schema = "dbo", Table = "My.Table]", Column = "Email" });

        var statement = Assert.Single(TSqlScript.AssertValid(sql));
        Assert.Contains("OBJECT_ID(N'[dbo].[My.Table]]]')", statement);
    }

    [Theory]
    [InlineData("Line\nBreak", "Type")]
    [InlineData("Label", "Type\u0001")]
    [InlineData("Label\r\n", "Type")]
    public void ControlCharacters_AreRejected(string label, string informationType) {
        Assert.Throws<DataClassificationException>(
            () => Generate(Create("dbo", "Users", "Email", label, informationType, "Low")));
    }

    private static CreateDataClassificationOperation Create(
        string? schema, string table, string column, string? label, string? informationType, string? rank)
        => new() {
            Schema = schema,
            Table = table,
            Column = column,
            Label = label,
            InformationType = informationType,
            Rank = rank
        };

    private static string Generate(params MigrationOperation[] operations) {
        var options = new DbContextOptionsBuilder()
            .UseSqlServer("Server=.;Database=Fake;Trusted_Connection=True;TrustServerCertificate=True")
            .UseDataClassificationSqlServer()
            .Options;

        using var context = new DbContext(options);
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations);

        // Joined without batch separators, the way commands can end up in a script block.
        return string.Join("\n", commands.Select(c => c.CommandText));
    }
}
