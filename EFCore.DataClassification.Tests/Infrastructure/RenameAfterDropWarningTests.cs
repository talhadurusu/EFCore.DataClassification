using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Tests.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;

namespace EFCore.DataClassification.Tests.Infrastructure;

/// <summary>
/// SQL Server can block when a migration drops a classified column and renames something after it.
/// </summary>
public class RenameAfterDropWarningTests {
    [Fact]
    public void DroppedColumn_AndRenamedColumn_Warn_NamingBoth() {
        var warning = Assert.Single(Warnings(Model(), Model(email: null, name: "FullName")));

        Assert.Contains("The classified column 'crm.Users.Email' is dropped", warning);
        Assert.Contains("the column 'Users.Name' is renamed", warning);
        Assert.Contains("first the rename, then the drop", warning);
    }

    [Fact]
    public void DroppedTable_AndRenamedColumn_Warn() {
        var warning = Assert.Single(Warnings(Model(), Model(name: "FullName", orders: false)));

        Assert.Contains("The classified table 'crm.Orders' is dropped", warning);
    }

    [Theory]
    [InlineData("People", "IX_Name", "the table 'Users' is renamed")]
    [InlineData("Users", "IX_Other", "the index 'IX_Name' is renamed")]
    public void OtherRenames_Warn(string table, string index, string expected) {
        var warning = Assert.Single(Warnings(Model(), Model(email: null, table: table, index: index)));

        Assert.Contains(expected, warning);
    }

    [Fact]
    public void SafeMigrations_DoNotWarn() {
        // Only a drop, only a rename, and a rename of the classified column itself.
        Assert.Empty(Warnings(Model(), Model(email: null, orders: false)));
        Assert.Empty(Warnings(Model(), Model(name: "FullName")));
        Assert.Empty(Warnings(Model(), Model(email: "Mail", name: "FullName", rank: SensitivityRank.Low)));
        Assert.Empty(Warnings(null, Model()));
    }

    [Fact]
    public void DroppedColumn_WithoutNativeClassification_DoesNotWarn() {
        Assert.Empty(Warnings(Model(rank: null), Model(email: null, name: "FullName")));
        Assert.Empty(Warnings(Model(computed: true), Model(email: null, name: "FullName")));
    }

    private static Action<ModelBuilder> Model(
        string? email = "Email", string name = "Name", string table = "Users", string index = "IX_Name",
        bool orders = true, bool computed = false, SensitivityRank? rank = SensitivityRank.High)
        => mb => {
            mb.HasDefaultSchema("crm");
            mb.Entity<User>(b => {
                b.ToTable(table);
                b.Property(u => u.Name).HasColumnName(name);
                b.HasIndex(u => u.Name).HasDatabaseName(index);

                if (email is null)
                    return;

                var property = b.Property<string>("Email").HasColumnName(email);
                if (computed)
                    property.HasComputedColumnSql("'x'");
                if (rank is { } value)
                    property.HasDataClassification("PII", "Email", value);
            });

            if (orders)
                mb.Entity<Order>().ToTable("Orders").Property(o => o.Note).HasDataClassification("PII", "Note", SensitivityRank.Low);
        };

    private static List<string> Warnings(Action<ModelBuilder>? source, Action<ModelBuilder> target) {
        using var log = new WarningLog();
        var options = new DbContextOptionsBuilder()
            .UseSqlServer("Server=.;Database=Fake")
            .UseDataClassificationSqlServer()
            .UseLoggerFactory(LoggerFactory.Create(b => b.AddProvider(log)))
            .Options;
        using var context = new DbContext(options);

        context.GetService<IMigrationsModelDiffer>().GetDifferences(
            source is null ? null : TestModel.Build(source).GetRelationalModel(),
            TestModel.Build(target).GetRelationalModel());

        return log.Messages;
    }

    private sealed class WarningLog : ILoggerProvider, ILogger {
        public List<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Dispose() { }

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
            var message = formatter(state, exception);
            if (IsEnabled(logLevel) && message.Contains("classified"))
                Messages.Add(message);
        }
    }

    private class User {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private class Order {
        public int Id { get; set; }
        public string Note { get; set; } = "";
    }
}
