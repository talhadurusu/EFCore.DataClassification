using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Infrastructure;
using EFCore.DataClassification.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace EFCore.DataClassification.Tests.SqlGenerator;

/// <summary>
/// sp_rename can block on a classification that the same migration has changed before it.
/// </summary>
public class DataClassificationOperationOrderTests {
    [Fact]
    public void RenamedColumns_AreClassifiedUnderTheirNewName_AfterTheLastRename() {
        AssertOrder(
            new MigrationOperation[] {
                Remove("Users", "A"), RenameColumn("Users", "A", "A2"), Create("Users", "A2"),
                Remove("Users", "B"), RenameColumn("Users", "B", "B2"), Create("Users", "B2")
            },
            "rename Users.A>A2", "rename Users.B>B2",
            "remove Users.A2", "create Users.A2", "remove Users.B2", "create Users.B2");
    }

    [Fact]
    public void SwappedColumns_AreTracked() {
        AssertOrder(
            new MigrationOperation[] {
                Remove("Users", "A"), RenameColumn("Users", "A", "Temp"), RenameColumn("Users", "B", "A"),
                RenameColumn("Users", "Temp", "B")
            },
            "rename Users.A>Temp", "rename Users.B>A", "rename Users.Temp>B", "remove Users.B");
    }

    [Fact]
    public void RenamedTable_IsTracked_WithItsNewSchema() {
        var remove = new RemoveDataClassificationOperation { Schema = "old", Table = "Users", Column = "A" };
        var rename = new RenameTableOperation { Schema = "old", Name = "Users", NewSchema = "new", NewName = "People" };

        var result = DataClassificationOperationOrder.ClassifyAfterRenames(new MigrationOperation[] { remove, rename });

        Assert.Same(rename, result[0]);
        var moved = Assert.IsType<RemoveDataClassificationOperation>(result[1]);
        Assert.Equal(("new", "People", "A"), (moved.Schema, moved.Table, moved.Column));
    }

    [Fact]
    public void OperationsOnTheColumn_AndCustomSql_KeepTheirPlace() {
        AssertOrder(
            new MigrationOperation[] {
                Remove("Users", "A"), new DropColumnOperation { Table = "Users", Name = "A" },
                Remove("Users", "B"), new AlterColumnOperation { Table = "Users", Name = "B" }, Create("Users", "B"),
                Remove("Users", "C"), new DropTableOperation { Name = "Users" },
                Remove("Other", "D"), new SqlOperation { Sql = "x" },
                RenameColumn("Other", "E", "F")
            },
            "remove Users.A", "DropColumnOperation", "remove Users.B", "AlterColumnOperation",
            "create Users.B", "remove Users.C", "DropTableOperation", "remove Other.D", "SqlOperation",
            "rename Other.E>F");
    }

    [Fact]
    public void SameNamesInAnotherTableOrSchema_AreNotMixedUp() {
        AssertOrder(
            new MigrationOperation[] {
                Remove("Users", "A"),
                RenameColumn("Orders", "A", "X"),
                new RenameColumnOperation { Schema = "sales", Table = "Users", Name = "A", NewName = "Y" }
            },
            "rename Orders.A>X", "rename Users.A>Y", "remove Users.A");
    }

    [Fact]
    public void WithoutRename_NothingMoves() {
        AssertOrder(
            new MigrationOperation[] {
                Remove("Users", "A"), new AddColumnOperation { Table = "Users", Name = "B" }, Create("Users", "B")
            },
            "remove Users.A", "AddColumnOperation", "create Users.B");
    }

    [Fact]
    public void MovedCreate_KeepsItsValues() {
        var result = DataClassificationOperationOrder.ClassifyAfterRenames(
            new MigrationOperation[] { Create("Users", "A"), RenameColumn("Users", "A", "B") });

        var create = Assert.IsType<CreateDataClassificationOperation>(result[1]);
        Assert.Equal(("B", "PII", "Email", "High"), (create.Column, create.Label, create.InformationType, create.Rank));
    }

    [Fact]
    public void SqlGenerator_UsesThisOrder() {
        var options = new DbContextOptionsBuilder()
            .UseSqlServer("Server=.;Database=Fake")
            .UseDataClassificationSqlServer()
            .Options;
        using var context = new DbContext(options);

        var sql = string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
            .Generate(new MigrationOperation[] { Remove("Users", "A"), RenameColumn("Users", "A", "B") })
            .Select(c => c.CommandText));

        Assert.InRange(sql.IndexOf("sp_rename", StringComparison.Ordinal), 0,
            sql.IndexOf("DROP SENSITIVITY CLASSIFICATION", StringComparison.Ordinal));
        Assert.Contains("[B]", sql);
        Assert.DoesNotContain("[Users].[A];", sql);
        TSqlScript.AssertValid(sql);
    }

    private static void AssertOrder(MigrationOperation[] operations, params string[] expected)
        => Assert.Equal(expected, DataClassificationOperationOrder.ClassifyAfterRenames(operations).Select(Short));

    private static string Short(MigrationOperation operation)
        => operation switch {
            RemoveDataClassificationOperation o => $"remove {o.Table}.{o.Column}",
            CreateDataClassificationOperation o => $"create {o.Table}.{o.Column}",
            RenameColumnOperation o => $"rename {o.Table}.{o.Name}>{o.NewName}",
            _ => operation.GetType().Name
        };

    private static RemoveDataClassificationOperation Remove(string table, string column)
        => new() { Table = table, Column = column };

    private static CreateDataClassificationOperation Create(string table, string column)
        => new() { Table = table, Column = column, Label = "PII", InformationType = "Email", Rank = "High" };

    private static RenameColumnOperation RenameColumn(string table, string column, string newName)
        => new() { Table = table, Name = column, NewName = newName };
}
