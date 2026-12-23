using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// A column of a user table.
    /// </summary>
    /// <param name="IsComputed">Computed columns cannot have native classification.</param>
    internal sealed record DatabaseColumn(string Schema, string Table, string Column, bool IsComputed = false);

    /// <summary>
    /// What the drift detection and the reports know about a database.
    /// </summary>
    /// <param name="DefaultSchema">Default schema of the database user.</param>
    internal sealed record DatabaseSnapshot(
        string DefaultSchema,
        bool NativeClassificationSupported,
        IReadOnlyList<DatabaseColumn> Columns,
        IReadOnlyList<DatabaseColumnClassification> Classifications);
}
