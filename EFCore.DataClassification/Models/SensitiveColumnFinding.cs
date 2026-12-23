namespace EFCore.DataClassification.Models {

    /// <summary>
    /// A column that needs attention: its name looks sensitive but it is not classified, or a property
    /// is classified but has no table column that could carry the classification.
    /// </summary>
    /// <param name="Entity">Name of the entity type.</param>
    /// <param name="Property">Name of the property; complex type properties are dotted, such as "Home.Street".</param>
    /// <param name="Schema">Schema of the table, or <c>null</c> for the default schema.</param>
    /// <param name="Table">The table, or <c>null</c> when the entity type has no table.</param>
    /// <param name="Column">The column, or <c>null</c> when the property has none.</param>
    /// <param name="Rule">Name of the rule that matched, or <c>null</c> for a classification without a column.</param>
    public sealed record SensitiveColumnFinding(
        string Entity, string Property, string? Schema, string? Table, string? Column, string? Rule) {

        /// <inheritdoc/>
        public override string ToString() {
            if (Rule is null)
                return $"{Entity}.{Property} is classified but has no column of its own (mapped to JSON or not to a table), " +
                       "so the classification is not applied.";

            var table = Schema is null ? Table : $"{Schema}.{Table}";
            return $"{Entity}.{Property} (column {table}.{Column}) looks sensitive (rule {Rule}) but is not classified.";
        }
    }
}
