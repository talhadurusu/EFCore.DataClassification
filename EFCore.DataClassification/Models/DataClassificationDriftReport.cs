namespace EFCore.DataClassification.Models {

    /// <summary>
    /// The differences between the classification of the model and that of a database.
    /// </summary>
    /// <param name="Items">The differences.</param>
    /// <param name="NativeClassificationSupported">
    /// Whether the server has native sensitivity classification. When it does not, only extended properties
    /// were compared.
    /// </param>
    public sealed record DataClassificationDriftReport(
        IReadOnlyList<DataClassificationDriftItem> Items, bool NativeClassificationSupported) {

        /// <summary>Whether there is any difference.</summary>
        public bool HasDrift => Items.Count > 0;

        /// <inheritdoc/>
        public override string ToString() {
            var summary = HasDrift
                ? $"{Items.Count} data classification difference(s) between the model and the database:" +
                  string.Concat(Items.Select(i => $"{Environment.NewLine}- {i}"))
                : "No data classification drift.";

            return NativeClassificationSupported
                ? summary
                : summary + Environment.NewLine +
                  "This server has no native sensitivity classification, so only extended properties were compared.";
        }
    }
}
