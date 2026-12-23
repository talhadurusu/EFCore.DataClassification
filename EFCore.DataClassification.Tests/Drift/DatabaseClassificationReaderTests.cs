using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Infrastructure;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Tests.SqlGenerator;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.Tests.Drift;

public class DatabaseClassificationReaderTests {
    public static TheoryData<string> Queries => new() {
        DatabaseClassificationReader.ServerSql,
        DatabaseClassificationReader.ColumnsSql,
        DatabaseClassificationReader.ExtendedPropertiesSql,
        DatabaseClassificationReader.NativeSql
    };

    [Theory]
    [MemberData(nameof(Queries))]
    public void Queries_AreValidTSql_ThatOnlySelects(string sql) {
        TSqlScript.AssertSingleSelect(sql);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void Permissions_Sufficient(bool native, bool viewDefinition, bool viewClassification)
        => DatabaseClassificationReader.EnsurePermissions(native, viewDefinition, viewClassification);

    [Theory]
    [InlineData(true, false, true, "VIEW DEFINITION.")]
    [InlineData(true, true, false, "VIEW ANY SENSITIVITY CLASSIFICATION.")]
    [InlineData(true, false, false, "VIEW DEFINITION and VIEW ANY SENSITIVITY CLASSIFICATION.")]
    [InlineData(false, false, false, "permission VIEW DEFINITION.")]
    public void Permissions_Missing_AreNamed(bool native, bool viewDefinition, bool viewClassification, string message) {
        var exception = Assert.Throws<DataClassificationException>(
            () => DatabaseClassificationReader.EnsurePermissions(native, viewDefinition, viewClassification));

        Assert.EndsWith(message, exception.Message);
    }

    [Fact]
    public void Rows_AreCombinedPerColumn() {
        var email = new DatabaseColumn("dbo", "Users", "Email");
        var phone = new DatabaseColumn("dbo", "Users", "Phone");

        var result = DatabaseClassificationReader.Combine(
            new[] { (email, (DataClassificationValues?)new("PII", "Email", "HIGH")) },
            new[] {
                (email, "DataClassification:Label", (string?)"PII"),
                (email, "DataClassification:Rank", "High"),
                (phone, "dataclassification:informationtype", "Phone")
            });

        Assert.Equal(
            new[] {
                new DatabaseColumnClassification(
                    "dbo", "Users", "Email", new("PII", "Email", "HIGH"), new("PII", null, "High")),
                new DatabaseColumnClassification("dbo", "Users", "Phone", null, new(null, "Phone", null))
            },
            result);
        Assert.Equal(("PII", "Email", "HIGH"), (result[0].Label, result[0].InformationType, result[0].Rank));
        Assert.Equal("Phone", result[1].InformationType);
    }

    [Fact]
    public async Task OtherProvider_IsRejected_ByEveryMethod() {
        var options = new DbContextOptionsBuilder().UseInMemoryDatabase("reader").Options;
        await using var context = new DbContext(options);

        var read = await Assert.ThrowsAsync<DataClassificationException>(
            () => context.Database.GetDataClassificationsAsync());
        var drift = await Assert.ThrowsAsync<DataClassificationException>(
            () => context.Database.GetDataClassificationDriftAsync());
        var ensure = await Assert.ThrowsAsync<DataClassificationException>(
            () => context.Database.EnsureNoDataClassificationDriftAsync());

        Assert.All(new[] { read, drift, ensure }, e => {
            Assert.Contains("only be read from SQL Server", e.Message);
            Assert.Contains("Microsoft.EntityFrameworkCore.InMemory", e.Message);
        });
    }
}
