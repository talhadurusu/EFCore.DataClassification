using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Infrastructure;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Extensions {
    public static class ModelExtensions {

        /// <summary>
        /// Finds table columns whose column or property name looks sensitive but that are neither classified
        /// nor marked as not sensitive, and classified properties that have no table column (mapped to JSON).
        /// </summary>
        /// <remarks>
        /// Boolean columns, and numeric or GUID foreign keys to a key that is not sensitive itself, are not
        /// reported. Date and time columns are only reported as a birth date, or by a rule added with
        /// <see cref="UnclassifiedColumnOptions.AddRule"/>.
        /// </remarks>
        /// <param name="model">The model of a context, such as <c>context.Model</c>.</param>
        /// <param name="options">Rules and exceptions; the default rules are used when omitted.</param>
        public static IReadOnlyList<SensitiveColumnFinding> FindUnclassifiedSensitiveColumns(
            this IModel model, UnclassifiedColumnOptions? options = null) {
            options ??= new UnclassifiedColumnOptions();
            var findings = new List<SensitiveColumnFinding>();

            foreach (var column in model.GetRelationalModel().Tables.SelectMany(t => t.Columns)) {
                var properties = column.PropertyMappings.Select(m => m.Property).ToList();

                if (properties.Any(p => DataClassificationColumns.GetWrittenValues(p) is not null))
                    continue;

                // A shared column needs an opt-out on every property that looks sensitive.
                foreach (var property in properties) {
                    if (property.FindAnnotation(DataClassificationConstants.NotSensitive) is not null
                        || options.Ignore?.Invoke(property) == true)
                        continue;

                    var rule = FindRule(options, property, column.Name);
                    if (rule is null)
                        continue;

                    var (entity, path) = DataClassificationColumns.Locate(property);
                    findings.Add(new SensitiveColumnFinding(
                        entity.DisplayName(), path, column.Table.Schema, column.Table.Name, column.Name, rule.Name));
                    break;
                }
            }

            foreach (var entityType in model.GetEntityTypes()) {
                foreach (var property in DataClassificationColumns.GetPropertiesIncludingComplex(entityType).Cast<IProperty>()) {
                    if (DataClassificationColumns.GetWrittenValues(property) is null
                        || property.GetTableColumnMappings().Any()
                        || options.Ignore?.Invoke(property) == true)
                        continue;

                    var (entity, path) = DataClassificationColumns.Locate(property);
                    findings.Add(new SensitiveColumnFinding(
                        entity.DisplayName(), path, entityType.GetSchema(), entityType.GetTableName(), null, null));
                }
            }

            return findings
                .OrderBy(f => f.Entity, StringComparer.Ordinal)
                .ThenBy(f => f.Property, StringComparer.Ordinal)
                .ThenBy(f => f.Table, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Throws when <see cref="FindUnclassifiedSensitiveColumns"/> finds anything, for use in a unit test.
        /// </summary>
        /// <exception cref="DataClassificationException">The message lists every finding.</exception>
        public static void EnsureSensitiveColumnsClassified(
            this IModel model, UnclassifiedColumnOptions? options = null) {
            var findings = model.FindUnclassifiedSensitiveColumns(options);
            if (findings.Count == 0)
                return;

            throw new DataClassificationException(
                $"{findings.Count} column(s) need attention. Classify them, or mark them as not sensitive with a reason." +
                string.Concat(findings.Select(f => $"{Environment.NewLine}- {f}")));
        }

        private static SensitiveNameRule? FindRule(UnclassifiedColumnOptions options, IProperty property, string column) {
            var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            if (type == typeof(bool))
                return null;

            var isNumberOrGuid = type == typeof(Guid) || Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.UInt64;
            if (isNumberOrGuid && property.IsForeignKey() && !ReferencesSensitiveKey(options, property))
                return null;

            var isDate = type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly)
                         || type == typeof(TimeOnly) || type == typeof(TimeSpan);

            return options.Rules.FirstOrDefault(rule =>
                (rule.AppliesToDates || !isDate)
                && (SensitiveNameRules.Matches(rule, property.Name, isNumberOrGuid)
                    || SensitiveNameRules.Matches(rule, column, isNumberOrGuid)));
        }

        /// <summary>
        /// A numeric or GUID foreign key usually holds a surrogate key, which says nothing. It holds sensitive
        /// data when the key it refers to is a natural one, such as a national ID number.
        /// </summary>
        private static bool ReferencesSensitiveKey(UnclassifiedColumnOptions options, IProperty property)
            => property.GetContainingForeignKeys().Any(foreignKey => {
                var index = foreignKey.Properties.ToList().IndexOf(property);
                var principal = foreignKey.PrincipalKey.Properties[index];
                return options.Rules.Any(rule => SensitiveNameRules.Matches(rule, principal.Name, isNumberOrGuid: true));
            });
    }
}
