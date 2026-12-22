using EFCore.DataClassification.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Extensions {
    public static class ModelBuilderExtensions {
        /// <summary>
        /// Scans the entities configured so far and finds properties with the [DataClassification] attribute.
        /// Saves the found data as EF Core Metadata (Annotation).
        /// </summary>
        /// <remarks>
        /// Optional when <see cref="DbContextOptionsBuilderExtensions.UseDataClassificationSqlServer"/> is used,
        /// because attributes are then applied automatically when the model is finalized.
        /// The Fluent API takes precedence over attributes, whether it is called before or after this method.
        /// </remarks>
        public static void UseDataClassification(this ModelBuilder modelBuilder)
            => DataClassificationConvention.Apply((IConventionModel)modelBuilder.Model);
    }
}
