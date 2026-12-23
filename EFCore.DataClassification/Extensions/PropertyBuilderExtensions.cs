using Microsoft.EntityFrameworkCore.Metadata.Builders;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Infrastructure;

namespace EFCore.DataClassification.Extensions;

public static class PropertyBuilderExtensions {
   
    private static void SetClassificationAnnotations( PropertyBuilder builder,string label,string informationType,
        SensitivityRank rank) {
        builder.HasAnnotation(DataClassificationConstants.Label, label);
        builder.HasAnnotation(DataClassificationConstants.InformationType, informationType);
        builder.HasAnnotation(DataClassificationConstants.Rank, rank);
    }

    /// <summary>
    /// Classifies the column of this property. Takes precedence over the [DataClassification] attribute.
    /// </summary>
    /// <exception cref="Exceptions.DataClassificationException">
    /// The label or information type is longer than 128 characters or contains control characters,
    /// or the rank is not a defined <see cref="SensitivityRank"/>.
    /// </exception>
    public static PropertyBuilder<TProperty> HasDataClassification<TProperty>(this PropertyBuilder<TProperty> propertyBuilder,string label,string informationType,SensitivityRank rank) {

        DataClassificationValidator.Validate(propertyBuilder.Metadata, label, informationType, rank);
        SetClassificationAnnotations(propertyBuilder, label, informationType, rank);
        return propertyBuilder;
    }

    /// <summary>
    /// Classifies the column of this complex type property. Takes precedence over the attribute on the property.
    /// A complex type that is mapped to JSON has no column per property, so nothing is written for it.
    /// </summary>
    /// <exception cref="Exceptions.DataClassificationException">
    /// The label or information type is longer than 128 characters or contains control characters,
    /// or the rank is not a defined <see cref="SensitivityRank"/>.
    /// </exception>
    public static ComplexTypePropertyBuilder<TProperty> HasDataClassification<TProperty>(this ComplexTypePropertyBuilder<TProperty> propertyBuilder, string label, string informationType, SensitivityRank rank) {

        DataClassificationValidator.Validate(propertyBuilder.Metadata, label, informationType, rank);
        propertyBuilder.HasAnnotation(DataClassificationConstants.Label, label);
        propertyBuilder.HasAnnotation(DataClassificationConstants.InformationType, informationType);
        propertyBuilder.HasAnnotation(DataClassificationConstants.Rank, rank);
        return propertyBuilder;
    }

    /// <summary>
    /// Records that the column of this property holds nothing sensitive, so that
    /// <see cref="ModelExtensions.FindUnclassifiedSensitiveColumns"/> does not report it.
    /// </summary>
    /// <exception cref="Exceptions.DataClassificationException">The reason is empty.</exception>
    public static PropertyBuilder<TProperty> IsNotSensitive<TProperty>(this PropertyBuilder<TProperty> propertyBuilder, string reason) {
        DataClassificationValidator.ValidateNotSensitiveReason(propertyBuilder.Metadata, reason);
        propertyBuilder.HasAnnotation(DataClassificationConstants.NotSensitive, reason);
        return propertyBuilder;
    }

    /// <inheritdoc cref="IsNotSensitive{TProperty}(PropertyBuilder{TProperty}, string)"/>
    public static ComplexTypePropertyBuilder<TProperty> IsNotSensitive<TProperty>(this ComplexTypePropertyBuilder<TProperty> propertyBuilder, string reason) {
        DataClassificationValidator.ValidateNotSensitiveReason(propertyBuilder.Metadata, reason);
        propertyBuilder.HasAnnotation(DataClassificationConstants.NotSensitive, reason);
        return propertyBuilder;
    }
}