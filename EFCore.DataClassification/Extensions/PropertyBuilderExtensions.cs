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
}