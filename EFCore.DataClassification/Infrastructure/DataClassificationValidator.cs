using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// Rules shared by the model (Fluent API and attributes) and the SQL generator.
    /// </summary>
    internal static class DataClassificationValidator {

        /// <summary>
        /// Validates the values configured for a property while the model is built.
        /// </summary>
        public static void Validate(IReadOnlyProperty property, string? label, string? informationType, SensitivityRank rank) {
            var targetName = DataClassificationColumns.GetDisplayName(property);
            var error = GetControlCharacterError(targetName, "Label", label)
                        ?? GetControlCharacterError(targetName, "InformationType", informationType)
                        ?? GetLengthError(targetName, "Label", label?.Trim(), DataClassificationConstants.MaxLabelLength)
                        ?? GetLengthError(targetName, "InformationType", informationType?.Trim(),
                            DataClassificationConstants.MaxInformationTypeLength)
                        ?? (Enum.IsDefined(rank)
                            ? null
                            : $"Invalid DataClassification Rank '{rank}' on '{targetName}'. " +
                              $"Allowed values: {DataClassificationConstants.GetAllowedRanksString()}.");

            if (error is null)
                return;

            throw property is IProperty modelProperty
                ? new DataClassificationException(modelProperty, error)
                : new DataClassificationException(error);
        }

        /// <summary>
        /// An opt-out must say why the column holds nothing sensitive.
        /// </summary>
        public static void ValidateNotSensitiveReason(IReadOnlyProperty property, string? reason) {
            if (!string.IsNullOrWhiteSpace(reason))
                return;

            var error = $"A reason is required to mark '{DataClassificationColumns.GetDisplayName(property)}' as not sensitive.";

            throw property is IProperty modelProperty
                ? new DataClassificationException(modelProperty, error)
                : new DataClassificationException(error);
        }

        public static string? GetControlCharacterError(string targetName, string valueName, string? value)
            => value is not null && value.Any(char.IsControl)
                ? $"DataClassification {valueName} on '{targetName}' contains control characters."
                : null;

        public static string? GetLengthError(string targetName, string valueName, string? value, int maxLength)
            => value is not null && value.Length > maxLength
                ? $"DataClassification {valueName} on '{targetName}' is too long ({value.Length} chars, max {maxLength})."
                : null;
    }
}
