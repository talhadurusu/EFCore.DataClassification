using EFCore.DataClassification.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace EFCore.DataClassification.IntegrationTests;

/// <summary>
/// Applies the difference between two models to a database, the way a migration does.
/// </summary>
internal static class MigrationRunner {
    public static async Task ApplyAsync(string connectionString, Action<ModelBuilder>? source, Action<ModelBuilder> target) {
        await using var context = CreateContext(connectionString, target);
        var commands = Generate(context, connectionString, source);

        await context.GetService<IMigrationCommandExecutor>()
            .ExecuteNonQueryAsync(commands, context.GetService<IRelationalConnection>());
    }

    /// <summary>
    /// Runs all commands as one batch, as happens to the statements inside a block of a script.
    /// </summary>
    public static async Task ApplyAsOneBatchAsync(string connectionString, Action<ModelBuilder> target) {
        await using var context = CreateContext(connectionString, target);
        var commands = Generate(context, connectionString, null);

        await Sql.ExecuteAsync(connectionString, string.Join("\n", commands.Select(c => c.CommandText)));
    }

    private static IReadOnlyList<MigrationCommand> Generate(
        DbContext context, string connectionString, Action<ModelBuilder>? source) {
        using var sourceContext = source is null ? null : CreateContext(connectionString, source);

        var targetModel = context.GetService<IDesignTimeModel>().Model;
        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(
            sourceContext?.GetService<IDesignTimeModel>().Model.GetRelationalModel(),
            targetModel.GetRelationalModel());

        return context.GetService<IMigrationsSqlGenerator>().Generate(operations, targetModel);
    }

    /// <summary>
    /// A context of the given model, as an application would have it.
    /// </summary>
    public static DbContext CreateContext(string connectionString, Action<ModelBuilder> configure) {
        var builder = new DbContextOptionsBuilder<ModelContext>();
        builder
            .UseSqlServer(connectionString)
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
}
