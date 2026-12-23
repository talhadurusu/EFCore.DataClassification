using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.Reporting {

    /// <summary>
    /// Numbers of classified columns.
    /// </summary>
    /// <param name="TotalClassifiedColumns">Number of classified columns.</param>
    /// <param name="ByRank">Numbers per rank, in upper case; "Unknown" for columns without a rank.</param>
    /// <param name="ByInformationType">Numbers per information type; "Unknown" for columns without one.</param>
    /// <param name="GeneratedAt">When the database was read, in UTC.</param>
    public sealed record ClassificationSummary(
        int TotalClassifiedColumns,
        IReadOnlyList<ClassificationCount> ByRank,
        IReadOnlyList<ClassificationCount> ByInformationType,
        DateTime GeneratedAt) {

        internal static ClassificationSummary Create(IReadOnlyList<DatabaseColumnClassification> classifications)
            => new(
                classifications.Count,
                Count(classifications.Select(c => c.Rank?.ToUpperInvariant())),
                Count(classifications.Select(c => c.InformationType)),
                DateTime.UtcNow);

        private static List<ClassificationCount> Count(IEnumerable<string?> values)
            => values
                .GroupBy(v => v ?? "Unknown", StringComparer.Ordinal)
                .Select(g => new ClassificationCount(g.Key, g.Count()))
                .OrderByDescending(c => c.Count)
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .ToList();
    }

    /// <summary>
    /// A number of columns with the same rank or information type.
    /// </summary>
    /// <param name="Name">The rank or information type.</param>
    /// <param name="Count">Number of columns.</param>
    public sealed record ClassificationCount(string Name, int Count);
}
