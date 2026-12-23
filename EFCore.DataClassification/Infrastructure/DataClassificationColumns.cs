using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// Rules shared by the migrations, the drift detection and the search for unclassified columns.
    /// </summary>
    internal static class DataClassificationColumns {

        /// <summary>
        /// Engines with native sensitivity classification: SQL Server 2019+ (version 15+),
        /// Azure SQL Database (engine edition 5) and Azure SQL Managed Instance (engine edition 8).
        /// Azure reports product version 12, so the version check alone would skip it.
        /// </summary>
        public const string SupportsSensitivityClassificationCondition =
            "TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15 " +
            "OR TRY_CONVERT(int, SERVERPROPERTY('EngineEdition')) IN (5, 8)";

        /// <summary>
        /// Gets the mapped property that determines the classification of the given column.
        /// </summary>
        /// <param name="column">The column to get the mapped property for.</param>
        /// <returns>The selected property, or <c>null</c> if no property is mapped to this column.</returns>
        /// <remarks>
        /// Several properties can share a column (for example TPH siblings). Classified properties win;
        /// among them the highest rank is used, and ties keep the mapping order.
        /// Without any classified property, the first mapped property is returned.
        /// Conflicting classifications do not throw, because old snapshots are processed here too.
        /// </remarks>
        public static IProperty? GetMappedProperty(IColumn column) {
            var properties = column.PropertyMappings.Select(m => m.Property).ToList();

            return properties.Where(HasClassification).OrderByDescending(GetRankOrder).FirstOrDefault()
                   ?? properties.FirstOrDefault();
        }

        /// <summary>
        /// Checks if a property has any classification metadata (label, informationType, or rank).
        /// </summary>
        public static bool HasClassification(IReadOnlyProperty property) {
            var label = GetAnnotation(property, DataClassificationConstants.Label);
            var infoType = GetAnnotation(property, DataClassificationConstants.InformationType);
            var rank = GetAnnotation(property, DataClassificationConstants.Rank);

            return !string.IsNullOrWhiteSpace(label)
                   || !string.IsNullOrWhiteSpace(infoType)
                   || !string.IsNullOrWhiteSpace(rank);
        }

        /// <summary>
        /// The values a migration writes for this property, or <c>null</c> when it writes nothing.
        /// </summary>
        public static DataClassificationValues? GetWrittenValues(IReadOnlyProperty property)
            => Normalize(
                GetAnnotation(property, DataClassificationConstants.Label),
                GetAnnotation(property, DataClassificationConstants.InformationType),
                GetAnnotation(property, DataClassificationConstants.Rank));

        /// <summary>
        /// Trims the values and treats empty ones, and the rank "None", as absent.
        /// </summary>
        public static DataClassificationValues? Normalize(string? label, string? informationType, string? rank) {
            label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
            informationType = string.IsNullOrWhiteSpace(informationType) ? null : informationType.Trim();
            rank = string.IsNullOrWhiteSpace(rank) || rank.Trim().Equals("None", StringComparison.OrdinalIgnoreCase)
                ? null
                : rank.Trim();

            return label is null && informationType is null && rank is null
                ? null
                : new DataClassificationValues(label, informationType, rank);
        }

        public static string? GetAnnotation(IReadOnlyProperty property, string key)
            => property.FindAnnotation(key)?.Value?.ToString();

        /// <summary>
        /// All properties of a type, including those of its complex properties at any depth.
        /// </summary>
        public static IEnumerable<IReadOnlyProperty> GetPropertiesIncludingComplex(IReadOnlyTypeBase type) {
            foreach (var property in type.GetDeclaredProperties())
                yield return property;

            foreach (var complexProperty in type.GetDeclaredComplexProperties()) {
                foreach (var property in GetPropertiesIncludingComplex(complexProperty.ComplexType))
                    yield return property;
            }
        }

        /// <summary>
        /// The entity type that contains the property, and the dotted path to it, such as "Home.Street".
        /// </summary>
        public static (IReadOnlyEntityType Entity, string Path) Locate(IReadOnlyProperty property) {
            var path = property.Name;
            var type = property.DeclaringType;

            while (type is IReadOnlyComplexType complexType) {
                path = $"{complexType.ComplexProperty.Name}.{path}";
                type = complexType.ComplexProperty.DeclaringType;
            }

            return ((IReadOnlyEntityType)type, path);
        }

        public static string GetDisplayName(IReadOnlyProperty property) {
            var (entity, path) = Locate(property);
            return $"{entity.DisplayName()}.{path}";
        }

        /// <summary>
        /// Orders ranks as None/absent &lt; Low &lt; Medium &lt; High &lt; Critical; unknown values come last.
        /// </summary>
        private static int GetRankOrder(IProperty property) {
            var rank = GetAnnotation(property, DataClassificationConstants.Rank);
            if (string.IsNullOrWhiteSpace(rank))
                return 0;

            return Array.FindIndex(DataClassificationConstants.AllowedRanks,
                r => r.Equals(rank.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }
}
