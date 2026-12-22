using EFCore.DataClassification.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Tests.Metadata;

/// <summary>
/// Builds a fresh model from a delegate, with the SQL Server services of the library registered.
/// </summary>
internal static class TestModel {
    private const string Cs = "Server=.;Database=Dummy;Trusted_Connection=True;TrustServerCertificate=True";

    public static IModel Build(Action<ModelBuilder> configure) {
        var builder = new DbContextOptionsBuilder<ModelContext>();
        builder
            .UseSqlServer(Cs)
            .UseDataClassificationSqlServer()
            .ReplaceService<IModelCacheKeyFactory, PerInstanceModelCacheKeyFactory>();

        using var context = new ModelContext(builder.Options, configure);
        return context.GetService<IDesignTimeModel>().Model;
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
