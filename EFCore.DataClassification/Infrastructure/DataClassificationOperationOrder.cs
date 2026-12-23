using EFCore.DataClassification.Operations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// Moves changes of classifications behind the renames of a migration.
    /// </summary>
    /// <remarks>
    /// After a classification has been removed or replaced, sp_rename can block on that change until the command
    /// times out: SQL Server creates statistics on a system table in a transaction of its own, which waits for the
    /// locks of the migration. A rename keeps the classification of a column, so it can be changed under the new name.
    /// This is done when SQL is generated, so that existing migrations are covered too.
    /// </remarks>
    internal static class DataClassificationOperationOrder {

        /// <summary>
        /// A classification operation that waits, with the current name of its column.
        /// </summary>
        private sealed record Waiting(MigrationOperation Operation, string? Schema, string Table, string Column);

        public static IReadOnlyList<MigrationOperation> ClassifyAfterRenames(IReadOnlyList<MigrationOperation> operations) {
            var lastRename = -1;
            for (var i = 0; i < operations.Count; i++) {
                if (IsRename(operations[i]))
                    lastRename = i;
            }

            var result = new List<MigrationOperation>(operations.Count);
            var waiting = new List<Waiting>();

            for (var i = 0; i < operations.Count; i++) {
                var operation = operations[i];

                if (i < lastRename && ToWaiting(operation) is { } classification) {
                    waiting.Add(classification);
                    continue;
                }

                for (var w = 0; w < waiting.Count;) {
                    if (MustFollow(operation, waiting[w])) {
                        result.Add(WithCurrentName(waiting[w]));
                        waiting.RemoveAt(w);
                    } else {
                        waiting[w] = Renamed(waiting[w], operation);
                        w++;
                    }
                }

                result.Add(operation);

                if (i == lastRename) {
                    result.AddRange(waiting.Select(WithCurrentName));
                    waiting.Clear();
                }
            }

            return result;
        }

        private static bool IsRename(MigrationOperation operation)
            => operation is RenameColumnOperation or RenameTableOperation or RenameIndexOperation or RenameSequenceOperation;

        private static Waiting? ToWaiting(MigrationOperation operation)
            => operation switch {
                RemoveDataClassificationOperation remove => new(remove, remove.Schema, remove.Table, remove.Column),
                CreateDataClassificationOperation create => new(create, create.Schema, create.Table, create.Column),
                _ => null
            };

        private static MigrationOperation WithCurrentName(Waiting waiting)
            => waiting.Operation is CreateDataClassificationOperation create
                ? new CreateDataClassificationOperation {
                    Schema = waiting.Schema,
                    Table = waiting.Table,
                    Column = waiting.Column,
                    Label = create.Label,
                    InformationType = create.InformationType,
                    Rank = create.Rank
                }
                : new RemoveDataClassificationOperation {
                    Schema = waiting.Schema,
                    Table = waiting.Table,
                    Column = waiting.Column
                };

        /// <summary>
        /// Whether an operation needs the classification to be changed before it runs.
        /// </summary>
        private static bool MustFollow(MigrationOperation operation, Waiting waiting)
            => operation switch {
                // What custom SQL does is unknown.
                SqlOperation => true,
                DropTableOperation drop => IsTable(waiting, drop.Schema, drop.Name),
                DropColumnOperation drop => IsColumn(waiting, drop.Schema, drop.Table, drop.Name),
                AlterColumnOperation alter => IsColumn(waiting, alter.Schema, alter.Table, alter.Name),
                _ => false
            };

        private static Waiting Renamed(Waiting waiting, MigrationOperation operation)
            => operation switch {
                RenameColumnOperation rename when IsColumn(waiting, rename.Schema, rename.Table, rename.Name)
                    => waiting with { Column = rename.NewName },
                RenameTableOperation rename when IsTable(waiting, rename.Schema, rename.Name)
                    => waiting with { Schema = rename.NewSchema, Table = rename.NewName ?? waiting.Table },
                _ => waiting
            };

        private static bool IsColumn(Waiting waiting, string? schema, string table, string column)
            => IsTable(waiting, schema, table) && Same(waiting.Column, column);

        private static bool IsTable(Waiting waiting, string? schema, string table)
            => Same(waiting.Schema ?? "", schema ?? "") && Same(waiting.Table, table);

        private static bool Same(string left, string right)
            => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
