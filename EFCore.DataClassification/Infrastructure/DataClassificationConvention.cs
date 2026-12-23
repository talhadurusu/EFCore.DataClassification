using System.Reflection;
using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Exceptions;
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
            foreach (var entityType in model.GetEntityTypes())
                Apply(entityType);
        }

        private static void Apply(IConventionTypeBase type) {
            foreach (var property in type.GetDeclaredProperties()) {
                Apply(property);
            }

            foreach (var complexProperty in type.GetDeclaredComplexProperties())
                Apply(complexProperty.ComplexType);
        }

        private static void Apply(IConventionProperty property) {
            // Shadow and field-only properties have no PropertyInfo and cannot carry the attribute.
            if (property.PropertyInfo is not { } member)
                return;

            if (member.GetCustomAttribute<NotSensitiveAttribute>() is { } notSensitive) {
                DataClassificationValidator.ValidateNotSensitiveReason(property, notSensitive.Reason);
                property.Builder.HasAnnotation(DataClassificationConstants.NotSensitive, notSensitive.Reason, fromDataAnnotation: true);
            }

            var attributes = member.GetCustomAttributes<DataClassificationAttribute>().ToList();
            if (attributes.Count == 0)
                return;

            if (attributes.Count > 1) {
                var names = attributes
                    .Select(a => $"[{a.GetType().Name.Replace("Attribute", "")}]")
                    .OrderBy(n => n, StringComparer.Ordinal);

                throw new DataClassificationException(
                    (IProperty)property,
                    $"'{DataClassificationColumns.GetDisplayName(property)}' has more than one classification attribute: " +
                    $"{string.Join(" and ", names)}. Keep one of them.");
            }

            var attribute = attributes[0];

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
