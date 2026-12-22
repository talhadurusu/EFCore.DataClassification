using System.Reflection;
using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Attributes;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// Applies [DataClassification] attributes when the model is finalized, so that entities configured
    /// at any point are found. Values are set at the data annotation configuration source, which means
    /// that the Fluent API always wins.
    /// </summary>
    internal sealed class DataClassificationConvention : IModelFinalizingConvention {

        private static readonly string[] AnnotationNames = {
            DataClassificationConstants.Label,
            DataClassificationConstants.InformationType,
            DataClassificationConstants.Rank
        };

        public void ProcessModelFinalizing(
            IConventionModelBuilder modelBuilder,
            IConventionContext<IConventionModelBuilder> context)
            => Apply(modelBuilder.Metadata);

        public static void Apply(IConventionModel model) {
            foreach (var entityType in model.GetEntityTypes()) {
                foreach (var property in entityType.GetDeclaredProperties()) {
                    Apply(property);
                }
            }
        }

        private static void Apply(IConventionProperty property) {
            // Shadow and field-only properties have no PropertyInfo and cannot carry the attribute.
            var attribute = property.PropertyInfo?.GetCustomAttribute<DataClassificationAttribute>();
            if (attribute is null)
                return;

            if (AnnotationNames.Any(name => IsExplicit(property.FindAnnotation(name)))) {
                // The Fluent API describes this property. Remove attribute values that were applied earlier.
                foreach (var name in AnnotationNames) {
                    if (property.FindAnnotation(name) is { } annotation && !IsExplicit(annotation))
                        property.RemoveAnnotation(name);
                }

                return;
            }

            DataClassificationValidator.Validate(property, attribute.Label, attribute.InformationType, attribute.Rank);

            property.Builder.HasAnnotation(DataClassificationConstants.Label, attribute.Label, fromDataAnnotation: true);
            property.Builder.HasAnnotation(DataClassificationConstants.InformationType, attribute.InformationType, fromDataAnnotation: true);
            property.Builder.HasAnnotation(DataClassificationConstants.Rank, attribute.Rank, fromDataAnnotation: true);
        }

        private static bool IsExplicit(IConventionAnnotation? annotation)
            => annotation?.GetConfigurationSource() == ConfigurationSource.Explicit;
    }
}
