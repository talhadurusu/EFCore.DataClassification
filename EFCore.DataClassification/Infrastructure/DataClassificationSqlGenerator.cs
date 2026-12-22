using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Operations;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Update;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// SQL generator that produces both custom extended properties
    /// and SQL Server's native sensitivity classification metadata
    /// (ADD SENSITIVITY CLASSIFICATION) based on DataClassification annotations.
    /// </summary>
    public sealed class DataClassificationSqlGenerator : SqlServerMigrationsSqlGenerator {

        /// <summary>
        /// Engines with native sensitivity classification: SQL Server 2019+ (version 15+),
        /// Azure SQL Database (engine edition 5) and Azure SQL Managed Instance (engine edition 8).
        /// Azure reports product version 12, so the version check alone would skip it.
        /// </summary>
        private const string SupportsSensitivityClassificationCondition =
            "TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15 " +
            "OR TRY_CONVERT(int, SERVERPROPERTY('EngineEdition')) IN (5, 8)";

        #region Ctor
        public DataClassificationSqlGenerator(
            MigrationsSqlGeneratorDependencies dependencies,
            ICommandBatchPreparer commandBatchPreparer)
            : base(dependencies, commandBatchPreparer) {
        }
        #endregion

        /// <summary>
        /// Generates SQL for data classification operations.
        /// </summary>
        protected override void Generate(MigrationOperation operation,IModel? model,MigrationCommandListBuilder builder) {

            switch (operation) {
                case CreateDataClassificationOperation create:
                    WriteDataClassification(
                        builder,
                        create.Schema,
                        create.Table,
                        create.Column,
                        create.Label,
                        create.InformationType,
                        create.Rank);
                    return;

            case RemoveDataClassificationOperation remove:
                ClearDataClassification(
                    builder,
                    remove.Schema ?? DataClassificationConstants.DefaultSchema,
                    remove.Table,
                    remove.Column);
                return;
            }

            base.Generate(operation, model, builder);
        }

        #region Orchestrator helpers (Write / Clear)

        /// <summary>
        /// Writes data classification from explicit string parameters
        /// </summary>
        /// <remarks>
        /// Used for custom migration operations (CreateDataClassificationOperation)
        /// </remarks>
        private void WriteDataClassification(
           MigrationCommandListBuilder builder,
           string? schema,
           string table,
           string column,
           string? label,
           string? informationType,
           string? rank) {

            var schemaName = schema ?? DataClassificationConstants.DefaultSchema;
            var targetName = $"{schemaName}.{table}.{column}";

            label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
            informationType = string.IsNullOrWhiteSpace(informationType) ? null : informationType.Trim();
            rank = string.IsNullOrWhiteSpace(rank) ? null : rank.Trim();

            ValidateDataClassification(targetName, label, informationType, rank);

            WriteDataClassificationCore(builder, schemaName, table, column, label, informationType, rank);
        }

        /// <summary>
        /// Removes all classification metadata (extended properties and sensitivity classification) from a column.
        /// </summary>
        private void ClearDataClassification(MigrationCommandListBuilder builder, string schemaName, string tableName, string columnName) {

            AppendDropExtendedProperty(builder, schemaName, tableName, columnName, DataClassificationConstants.Label);
            AppendDropExtendedProperty(builder, schemaName, tableName, columnName, DataClassificationConstants.InformationType);
            AppendDropExtendedProperty(builder, schemaName, tableName, columnName, DataClassificationConstants.Rank);

            AppendDropSensitivityClassification(builder, schemaName, tableName, columnName);

            builder.EndCommand(); 
        }


        #endregion

        #region Core logic
        /// <summary>
        /// Core logic for writing data classification metadata..
        /// </summary>
        /// <remarks>
        /// This method:
        /// 1. Checks if any classification data exists (early return if empty)
        /// 2. Writes extended properties for each classification component
        /// 3. Writes SQL Server native sensitivity classification
        /// </remarks>
        /// 
        private void WriteDataClassificationCore(MigrationCommandListBuilder builder,string schemaName,string tableName,string columnName,string? label,string? informationType,string? rank) {
           
            if (string.Equals(rank, "None", StringComparison.OrdinalIgnoreCase))
                rank = null;

            if (string.IsNullOrWhiteSpace(label)
                && string.IsNullOrWhiteSpace(informationType)
                && string.IsNullOrWhiteSpace(rank))
                return;

            if (!string.IsNullOrWhiteSpace(label))
                AppendExtendedProperty(builder, schemaName, tableName, columnName, DataClassificationConstants.Label, label);

            if (!string.IsNullOrWhiteSpace(informationType))
                AppendExtendedProperty(builder, schemaName, tableName, columnName, DataClassificationConstants.InformationType, informationType);

            if (!string.IsNullOrWhiteSpace(rank))
                AppendExtendedProperty(builder, schemaName, tableName, columnName, DataClassificationConstants.Rank, rank);

            AppendSensitivityClassification(builder, schemaName, tableName, columnName, label, informationType, rank);

            builder.EndCommand(); 
        }
        #endregion

        #region Extended property helpers

        /// <summary>
        /// Adds or updates an extended property. Uses IF EXISTS to update if present, otherwise adds it.
        /// </summary>
        private void AppendExtendedProperty(
            MigrationCommandListBuilder builder,
            string schemaName,
            string tableName,
            string columnName,
            string propertyName,
            string propertyValue) {
            var helper = Dependencies.SqlGenerationHelper;
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var fullName = helper.DelimitIdentifier(tableName, schemaName);
            var fullNameLiteral = stringMapping.GenerateSqlLiteral(fullName);

            var nameLiteral = stringMapping.GenerateSqlLiteral(propertyName);
            var schemaLiteral = stringMapping.GenerateSqlLiteral(schemaName);
            var tableLiteral = stringMapping.GenerateSqlLiteral(tableName);
            var columnLiteral = stringMapping.GenerateSqlLiteral(columnName);
            var valueLiteral = stringMapping.GenerateSqlLiteral(propertyValue);

            builder.AppendLine(
            $"""
                IF EXISTS (
                    SELECT 1
                    FROM sys.extended_properties ep
                    WHERE ep.name = {nameLiteral}
                      AND ep.major_id = OBJECT_ID({fullNameLiteral})
                      AND ep.minor_id = COLUMNPROPERTY(OBJECT_ID({fullNameLiteral}), {columnLiteral}, 'ColumnId')
                )
                    EXEC sys.sp_updateextendedproperty
                        @name = {nameLiteral},
                        @value = {valueLiteral},
                        @level0type = N'SCHEMA', @level0name = {schemaLiteral},
                        @level1type = N'TABLE',  @level1name = {tableLiteral},
                        @level2type = N'COLUMN', @level2name = {columnLiteral};
                ELSE
                    EXEC sys.sp_addextendedproperty
                        @name = {nameLiteral},
                        @value = {valueLiteral},
                        @level0type = N'SCHEMA', @level0name = {schemaLiteral},
                        @level1type = N'TABLE',  @level1name = {tableLiteral},
                        @level2type = N'COLUMN', @level2name = {columnLiteral};
            """);
        }


        /// <summary>
        /// Drops an extended property if it exists.
        /// </summary>
        private void AppendDropExtendedProperty(MigrationCommandListBuilder builder,string schemaName,string tableName,string columnName,string propertyName) {

            var helper = Dependencies.SqlGenerationHelper;
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var fullName = helper.DelimitIdentifier(tableName, schemaName);
            var fullNameLiteral = stringMapping.GenerateSqlLiteral(fullName);
            var columnLiteral = stringMapping.GenerateSqlLiteral(columnName);
            var nameLiteral = stringMapping.GenerateSqlLiteral(propertyName);
            var schemaLiteral = stringMapping.GenerateSqlLiteral(schemaName);
            var tableLiteral = stringMapping.GenerateSqlLiteral(tableName);

            builder
                .AppendLine(
                    $"""
             IF EXISTS (
                 SELECT 1
                 FROM sys.extended_properties ep
                 WHERE ep.name = {nameLiteral}
                   AND ep.major_id = OBJECT_ID({fullNameLiteral})
                   AND ep.minor_id = COLUMNPROPERTY(OBJECT_ID({fullNameLiteral}), {columnLiteral}, 'ColumnId')
             )
                 EXEC sys.sp_dropextendedproperty
                     @name = {nameLiteral},
                     @level0type = N'SCHEMA', @level0name = {schemaLiteral},
                     @level1type = N'TABLE',  @level1name = {tableLiteral},
                     @level2type = N'COLUMN', @level2name = {columnLiteral};
             """);
        }
        #endregion


        #region Sensitivity classification helpers

        /// <summary>
        /// Drops SQL Server sensitivity classification. Only runs on SQL Server 2019+ and Azure SQL.
        /// </summary>
        private void AppendDropSensitivityClassification(
            MigrationCommandListBuilder builder,
            string schemaName,
            string tableName,
            string columnName) {
            var helper = Dependencies.SqlGenerationHelper;
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var delimitedTable = helper.DelimitIdentifier(tableName, schemaName);
            var delimitedColumn = helper.DelimitIdentifier(columnName);
            var objectName = $"{schemaName}.{tableName}";
            
            var objectNameLiteral = stringMapping.GenerateSqlLiteral(objectName);
            var columnNameLiteral = stringMapping.GenerateSqlLiteral(columnName);

            var innerSql =
                $"""
                IF EXISTS (
                    SELECT 1
                    FROM sys.sensitivity_classifications sc
                    WHERE sc.major_id = OBJECT_ID({objectNameLiteral})
                      AND sc.minor_id = COLUMNPROPERTY(OBJECT_ID({objectNameLiteral}), {columnNameLiteral}, 'ColumnId')
                )
                    DROP SENSITIVITY CLASSIFICATION FROM {delimitedTable}.{delimitedColumn};
                """;

            var innerSqlLiteral = stringMapping.GenerateSqlLiteral(innerSql);
            builder.AppendLine(
               $"""
                 IF {SupportsSensitivityClassificationCondition}
                 BEGIN
                 DECLARE @__dc_stmt nvarchar(max) = {innerSqlLiteral};
                 EXEC sys.sp_executesql @__dc_stmt;
                 END
               """);


        }



        /// <summary>
        /// Adds SQL Server sensitivity classification. Converts C# rank enum to SQL keywords (LOW, MEDIUM, etc).
        /// Only runs on SQL Server 2019+ and Azure SQL.
        /// </summary>
        private void AppendSensitivityClassification(MigrationCommandListBuilder builder, string schemaName, string tableName, string columnName, string? label, string? informationType, string? rankString) {
            if (string.IsNullOrWhiteSpace(label)
                && string.IsNullOrWhiteSpace(informationType)
                && string.IsNullOrWhiteSpace(rankString))
                return;

            string? sqlRank = null;

            if (!string.IsNullOrWhiteSpace(rankString)) {
                var normalized = rankString.Trim();
                if (!string.Equals(normalized, "None", StringComparison.OrdinalIgnoreCase)) {
                    sqlRank = normalized.ToUpperInvariant() switch {
                        "LOW" => "LOW",
                        "MEDIUM" => "MEDIUM",
                        "HIGH" => "HIGH",
                        "CRITICAL" => "CRITICAL",
                        _ => throw new DataClassificationException(
                            $"Invalid DataClassification Rank '{rankString}' on '{schemaName}.{tableName}.{columnName}'. " +
                            $"Allowed values: {DataClassificationConstants.GetAllowedRanksString()}.")
                    };
                }
            }


            var helper = Dependencies.SqlGenerationHelper;
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var fullName = helper.DelimitIdentifier(tableName, schemaName);
            var delimitedColumn = helper.DelimitIdentifier(columnName);

            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(label))
                parts.Add($"LABEL = {stringMapping.GenerateSqlLiteral(label)}");

            if (!string.IsNullOrWhiteSpace(informationType))
                parts.Add($"INFORMATION_TYPE = {stringMapping.GenerateSqlLiteral(informationType)}");

            if (!string.IsNullOrWhiteSpace(sqlRank))
                parts.Add($"RANK = {sqlRank}");

            if (parts.Count == 0)
                return;

            var innerSql =
                $"ADD SENSITIVITY CLASSIFICATION TO {fullName}.{delimitedColumn} WITH ({string.Join(", ", parts)});";

            var innerSqlLiteral = stringMapping.GenerateSqlLiteral(innerSql);
            builder.AppendLine(
                $"""
                IF {SupportsSensitivityClassificationCondition}
                BEGIN
                    DECLARE @__dc_stmt nvarchar(max) = {innerSqlLiteral};
                    EXEC sys.sp_executesql @__dc_stmt;
                END
                """);
        }


        #endregion

        /// <summary>
        /// Validates classification parameters: rank must be valid, label and informationType must not exceed max length.
        /// </summary>
        private static void ValidateDataClassification(string targetName,string? label,string? informationType,string? rank) {
          

            if (label is null && informationType is null && rank is null)
                return;

            if (rank is not null && !DataClassificationConstants.IsValidRank(rank)) {
                throw new DataClassificationException(
                    $"Invalid DataClassification Rank '{rank}' on '{targetName}'. " +
                    $"Allowed values: {DataClassificationConstants.GetAllowedRanksString()}.");
            }

            if (label is not null && label.Length > DataClassificationConstants.MaxLabelLength) {
                throw new DataClassificationException(
                    $"DataClassification Label on '{targetName}' is too long " +
                    $"({label.Length} chars, max {DataClassificationConstants.MaxLabelLength}).");
            }

            if (informationType is not null && informationType.Length > DataClassificationConstants.MaxInformationTypeLength) {
                throw new DataClassificationException(
                    $"DataClassification InformationType on '{targetName}' is too long " +
                    $"({informationType.Length} chars, max {DataClassificationConstants.MaxInformationTypeLength}).");
            }
        }





    }
}
