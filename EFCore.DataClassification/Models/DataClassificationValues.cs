namespace EFCore.DataClassification.Models {

    /// <summary>
    /// The classification of a column; an absent part is <c>null</c>.
    /// </summary>
    /// <param name="Label">The sensitivity label.</param>
    /// <param name="InformationType">The information type.</param>
    /// <param name="Rank">The rank as stored: SQL Server reports native ranks in upper case.</param>
    public sealed record DataClassificationValues(string? Label, string? InformationType, string? Rank);
}
