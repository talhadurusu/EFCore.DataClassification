using System.Text.Json.Serialization;

namespace EFCore.DataClassification.Models {

    /// <summary>
    /// How the database differs from the model.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<DataClassificationDriftKind>))]
    public enum DataClassificationDriftKind {
        /// <summary>The model classifies the column, the database does not.</summary>
        Missing,
        /// <summary>Both classify the column, with different values.</summary>
        Changed,
        /// <summary>The database classifies a column that the model does not classify.</summary>
        Unexpected,
        /// <summary>A table of the model does not exist.</summary>
        MissingTable,
        /// <summary>A column of the model does not exist.</summary>
        MissingColumn
    }

    /// <summary>
    /// Where SQL Server keeps a classification.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<DataClassificationSource>))]
    public enum DataClassificationSource {
        /// <summary>Native sensitivity classification.</summary>
        Native,
        /// <summary>The DataClassification extended properties.</summary>
        ExtendedProperties
    }

    /// <summary>
    /// One difference between the model and the database.
    /// </summary>
    /// <param name="Kind">The kind of difference.</param>
    /// <param name="Source">Which metadata differs, or <c>null</c> for a missing table or column.</param>
    /// <param name="Schema">Schema of the table.</param>
    /// <param name="Table">The table.</param>
    /// <param name="Column">The column, or <c>null</c> for a missing table.</param>
    /// <param name="Expected">The values of the model, or <c>null</c> when it has none.</param>
    /// <param name="Actual">The values of the database, or <c>null</c> when it has none.</param>
    public sealed record DataClassificationDriftItem(
        DataClassificationDriftKind Kind,
        DataClassificationSource? Source,
        string Schema,
        string Table,
        string? Column,
        DataClassificationValues? Expected,
        DataClassificationValues? Actual) {

        /// <summary>
        /// For <see cref="DataClassificationDriftKind.Changed"/>: which of "Label", "InformationType" and "Rank"
        /// differ. Empty otherwise.
        /// </summary>
        public IReadOnlyList<string> ChangedFields {
            get {
                var fields = new List<string>();
                if (Kind != DataClassificationDriftKind.Changed || Expected is null || Actual is null)
                    return fields;

                if (!string.Equals(Expected.Label, Actual.Label, StringComparison.Ordinal))
                    fields.Add(nameof(DataClassificationValues.Label));
                if (!string.Equals(Expected.InformationType, Actual.InformationType, StringComparison.Ordinal))
                    fields.Add(nameof(DataClassificationValues.InformationType));
                if (!string.Equals(Expected.Rank, Actual.Rank, StringComparison.OrdinalIgnoreCase))
                    fields.Add(nameof(DataClassificationValues.Rank));

                return fields;
            }
        }

        /// <inheritdoc/>
        public override string ToString() {
            var target = Column is null ? $"{Schema}.{Table}" : $"{Schema}.{Table}.{Column}";
            var prefix = Source is null ? $"{Kind} {target}" : $"{Kind} ({Source}) {target}";

            return Kind switch {
                DataClassificationDriftKind.Missing => $"{prefix}: expected {Describe(Expected)}",
                DataClassificationDriftKind.Unexpected => $"{prefix}: actual {Describe(Actual)}",
                DataClassificationDriftKind.Changed => $"{prefix}: " + string.Join("; ", ChangedFields.Select(
                    f => $"{f} expected '{Field(Expected, f)}', actual '{Field(Actual, f)}'")),
                _ => prefix
            };
        }

        private static string Describe(DataClassificationValues? values)
            => $"label '{values?.Label}', information type '{values?.InformationType}', rank '{values?.Rank}'";

        private static string? Field(DataClassificationValues? values, string field)
            => field switch {
                nameof(DataClassificationValues.Label) => values?.Label,
                nameof(DataClassificationValues.InformationType) => values?.InformationType,
                _ => values?.Rank
            };
    }
}
