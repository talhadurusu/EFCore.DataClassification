using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// A table of the model. <paramref name="Schema"/> is <c>null</c> for the default schema of the user.
    /// </summary>
    internal sealed record ModelTable(string? Schema, string Name, IReadOnlyList<ModelColumn> Columns);

    /// <summary>
    /// A column of the model with the values a migration writes for it.
    /// </summary>
    internal sealed record ModelColumn(string Name, DataClassificationValues? Values);

    /// <summary>
    /// Compares the model with a database. Identifiers are compared without regard to case.
    /// </summary>
    internal static class DataClassificationDriftComparer {

        public static List<ModelTable> GetTables(IRelationalModel model)
            => model.Tables
                .Select(table => new ModelTable(
                    table.Schema,
                    table.Name,
                    table.Columns
                        .Select(column => new ModelColumn(
                            column.Name,
                            DataClassificationColumns.GetMappedProperty(column) is { } property
                                ? DataClassificationColumns.GetWrittenValues(property)
                                : null))
                        .ToList()))
                .ToList();

        public static DataClassificationDriftReport Compare(
            IReadOnlyList<ModelTable> model, DatabaseSnapshot database, bool includeAllTables) {
            var comparer = StringComparer.OrdinalIgnoreCase;
            var items = new List<DataClassificationDriftItem>();

            var databaseTables = database.Columns
                .GroupBy(c => Key(c.Schema, c.Table), comparer)
                .ToDictionary(g => g.Key, g => g.Select(c => c.Column).ToHashSet(comparer), comparer);

            var computed = database.Columns
                .Where(c => c.IsComputed)
                .Select(c => Key(c.Schema, c.Table, c.Column))
                .ToHashSet(comparer);

            var actual = database.Classifications
                .ToDictionary(c => Key(c.Schema, c.Table, c.Column), comparer);

            var expectedColumns = new Dictionary<string, DataClassificationValues>(comparer);
            var modelTables = new HashSet<string>(comparer);
            var missing = new HashSet<string>(comparer);

            foreach (var table in model) {
                var schema = table.Schema ?? ResolveSchema(table.Name, database.DefaultSchema, databaseTables);
                var tableKey = Key(schema, table.Name);
                modelTables.Add(tableKey);

                if (!databaseTables.TryGetValue(tableKey, out var columns)) {
                    if (missing.Add(tableKey)) {
                        items.Add(new DataClassificationDriftItem(
                            DataClassificationDriftKind.MissingTable, null, schema, table.Name, null, null, null));
                    }

                    continue;
                }

                foreach (var column in table.Columns) {
                    var columnKey = Key(schema, table.Name, column.Name);

                    if (!columns.Contains(column.Name)) {
                        if (missing.Add(columnKey)) {
                            items.Add(new DataClassificationDriftItem(
                                DataClassificationDriftKind.MissingColumn, null, schema, table.Name, column.Name,
                                column.Values, null));
                        }

                        continue;
                    }

                    if (column.Values is not null)
                        expectedColumns[columnKey] = column.Values;
                }
            }

            var sources = database.NativeClassificationSupported
                ? new[] { DataClassificationSource.Native, DataClassificationSource.ExtendedProperties }
                : new[] { DataClassificationSource.ExtendedProperties };

            foreach (var source in sources) {
                foreach (var (key, expected) in expectedColumns) {
                    // SQL Server has no native classification for computed columns, so none was written.
                    if (source == DataClassificationSource.Native && computed.Contains(key))
                        continue;

                    var found = actual.GetValueOrDefault(key);
                    var values = found is null ? null : Values(found, source);
                    var parts = key.Split('\0');

                    var item = new DataClassificationDriftItem(
                        values is null ? DataClassificationDriftKind.Missing : DataClassificationDriftKind.Changed,
                        source, found?.Schema ?? parts[0], found?.Table ?? parts[1], found?.Column ?? parts[2],
                        expected, values);

                    if (values is null || item.ChangedFields.Count > 0)
                        items.Add(item);
                }

                foreach (var (key, found) in actual) {
                    if (Values(found, source) is not { } values || expectedColumns.ContainsKey(key))
                        continue;

                    if (!includeAllTables && !modelTables.Contains(Key(found.Schema, found.Table)))
                        continue;

                    items.Add(new DataClassificationDriftItem(
                        DataClassificationDriftKind.Unexpected, source, found.Schema, found.Table, found.Column,
                        null, values));
                }
            }

            return new DataClassificationDriftReport(
                items
                    .OrderBy(i => i.Schema, comparer)
                    .ThenBy(i => i.Table, comparer)
                    .ThenBy(i => i.Column, comparer)
                    .ThenBy(i => i.Source)
                    .ToList(),
                database.NativeClassificationSupported);
        }

        /// <summary>
        /// The way SQL Server resolves the unqualified names of EF Core, and the generator does:
        /// default schema of the user, then dbo.
        /// </summary>
        private static string ResolveSchema(
            string table, string defaultSchema, Dictionary<string, HashSet<string>> databaseTables)
            => !databaseTables.ContainsKey(Key(defaultSchema, table))
               && databaseTables.ContainsKey(Key(Annotations.DataClassificationConstants.DefaultSchema, table))
                ? Annotations.DataClassificationConstants.DefaultSchema
                : defaultSchema;

        private static DataClassificationValues? Values(
            DatabaseColumnClassification classification, DataClassificationSource source)
            => source == DataClassificationSource.Native ? classification.Native : classification.ExtendedProperties;

        // SQL Server names cannot contain the null character.
        private static string Key(params string[] parts) => string.Join('\0', parts);
    }
}
