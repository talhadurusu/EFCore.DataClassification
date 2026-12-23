namespace EFCore.DataClassification.Models {

    /// <summary>
    /// A classified column as the database describes it.
    /// </summary>
    /// <param name="Schema">Schema of the table.</param>
    /// <param name="Table">The table.</param>
    /// <param name="Column">The column.</param>
    /// <param name="Native">Native sensitivity classification, or <c>null</c> when there is none.</param>
    /// <param name="ExtendedProperties">The DataClassification extended properties, or <c>null</c> when there are none.</param>
    public sealed record DatabaseColumnClassification(
        string Schema,
        string Table,
        string Column,
        DataClassificationValues? Native,
        DataClassificationValues? ExtendedProperties) {

        /// <summary>Label of the native classification, else of the extended properties.</summary>
        public string? Label => (Native ?? ExtendedProperties)?.Label;

        /// <summary>Information type of the native classification, else of the extended properties.</summary>
        public string? InformationType => (Native ?? ExtendedProperties)?.InformationType;

        /// <summary>Rank of the native classification, else of the extended properties.</summary>
        public string? Rank => (Native ?? ExtendedProperties)?.Rank;
    }
}
