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
        /// Keeps variable names unique: a script can put several operations into one batch.
        /// </summary>
        private int _variableCounter;

        #region Ctor
        public DataClassificationSqlGenerator(
            MigrationsSqlGeneratorDependencies dependencies,
            ICommandBatchPreparer commandBatchPreparer)
            : base(dependencies, commandBatchPreparer) {
        }
        #endregion

        public override IReadOnlyList<MigrationCommand> Generate(
            IReadOnlyList<MigrationOperation> operations,
            IModel? model = null,
            MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default)
            => base.Generate(DataClassificationOperationOrder.ClassifyAfterRenames(operations), model, options);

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
                    remove.Schema,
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

            var targetName = GetTargetName(schema, table, column);

            ValidateControlCharacters(targetName, label, informationType);

            label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
            informationType = string.IsNullOrWhiteSpace(informationType) ? null : informationType.Trim();
            rank = string.IsNullOrWhiteSpace(rank) ? null : rank.Trim();

            ValidateDataClassification(targetName, label, informationType, rank);

            WriteDataClassificationCore(builder, schema, table, column, label, informationType, rank);
        }

        /// <summary>
        /// Removes all classification metadata (extended properties and sensitivity classification) from a column.
        /// </summary>
        private void ClearDataClassification(MigrationCommandListBuilder builder, string? schema, string tableName, string columnName) {

            var target = DeclareTarget(builder, schema, tableName);

            AppendDropExtendedProperty(builder, target, tableName, columnName, DataClassificationConstants.Label);
            AppendDropExtendedProperty(builder, target, tableName, columnName, DataClassificationConstants.InformationType);
            AppendDropExtendedProperty(builder, target, tableName, columnName, DataClassificationConstants.Rank);

            AppendDropSensitivityClassification(builder, target, tableName, columnName);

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
        private void WriteDataClassificationCore(MigrationCommandListBuilder builder,string? schema,string tableName,string columnName,string? label,string? informationType,string? rank) {
           
            if (string.Equals(rank, "None", StringComparison.OrdinalIgnoreCase))
                rank = null;

            if (string.IsNullOrWhiteSpace(label)
                && string.IsNullOrWhiteSpace(informationType)
                && string.IsNullOrWhiteSpace(rank))
                return;

            var target = DeclareTarget(builder, schema, tableName);

            if (!string.IsNullOrWhiteSpace(label))
                AppendExtendedProperty(builder, target, tableName, columnName, DataClassificationConstants.Label, label);

            if (!string.IsNullOrWhiteSpace(informationType))
                AppendExtendedProperty(builder, target, tableName, columnName, DataClassificationConstants.InformationType, informationType);

            if (!string.IsNullOrWhiteSpace(rank))
                AppendExtendedProperty(builder, target, tableName, columnName, DataClassificationConstants.Rank, rank);

            AppendSensitivityClassification(builder, target, tableName, columnName, label, informationType, rank);

            builder.EndCommand(); 
        }
        #endregion

        #region Target helpers

        /// <summary>
        /// How the table of an operation is referred to in SQL.
        /// </summary>
        /// <param name="Schema">The explicit schema, or <c>null</c> when it is resolved at run time.</param>
        /// <param name="SchemaExpression">Literal or variable that holds the schema name.</param>
        /// <param name="ObjectExpression">Literal or variable that holds the delimited table name.</param>
        private sealed record ClassificationTarget(string? Schema, string SchemaExpression, string ObjectExpression);

        /// <summary>
        /// An explicit schema is written as a literal. Without one, the table is resolved when the script runs,
        /// the way SQL Server resolves the unqualified names of EF Core: default schema of the user, then dbo.
        /// </summary>
        private ClassificationTarget DeclareTarget(MigrationCommandListBuilder builder, string? schema, string tableName) {
            var helper = Dependencies.SqlGenerationHelper;
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            if (!string.IsNullOrEmpty(schema)) {
                return new ClassificationTarget(
                    schema,
                    stringMapping.GenerateSqlLiteral(schema),
                    stringMapping.GenerateSqlLiteral(helper.DelimitIdentifier(tableName, schema)));
            }

            var schemaVariable = Uniquify("@__dc_schema");
            var objectVariable = Uniquify("@__dc_object");
            var unqualifiedLiteral = stringMapping.GenerateSqlLiteral(helper.DelimitIdentifier(tableName));
            var tableLiteral = stringMapping.GenerateSqlLiteral("." + helper.DelimitIdentifier(tableName));

            builder
                .AppendLine($"DECLARE {schemaVariable} AS sysname;")
                .AppendLine($"SET {schemaVariable} = ISNULL(OBJECT_SCHEMA_NAME(OBJECT_ID({unqualifiedLiteral})), SCHEMA_NAME());")
                .AppendLine($"DECLARE {objectVariable} AS nvarchar(776) = QUOTENAME({schemaVariable}) + {tableLiteral};");

            return new ClassificationTarget(null, schemaVariable, objectVariable);
        }

        /// <summary>
        /// Builds the expression for dynamic SQL in which the column name follows <paramref name="statement"/>.
        /// </summary>
        private string BuildColumnStatement(ClassificationTarget target, string statement, string tableName, string columnName, string suffix) {
            var helper = Dependencies.SqlGenerationHelper;
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var column = helper.DelimitIdentifier(columnName);

            if (target.Schema is not null) {
                var table = helper.DelimitIdentifier(tableName, target.Schema);
                return stringMapping.GenerateSqlLiteral($"{statement} {table}.{column}{suffix}");
            }

            var head = stringMapping.GenerateSqlLiteral(statement + " ");
            var tail = stringMapping.GenerateSqlLiteral($".{helper.DelimitIdentifier(tableName)}.{column}{suffix}");

            return $"{head} + QUOTENAME({target.SchemaExpression}) + {tail}";
        }

        private string Uniquify(string variableName)
            => $"{variableName}{_variableCounter++}";

        private static string GetTargetName(string? schema, string tableName, string columnName)
            => string.IsNullOrEmpty(schema) ? $"{tableName}.{columnName}" : $"{schema}.{tableName}.{columnName}";

        #endregion

        #region Extended property helpers

        /// <summary>
        /// Adds or updates an extended property. Uses IF EXISTS to update if present, otherwise adds it.
        /// </summary>
        private void AppendExtendedProperty(
            MigrationCommandListBuilder builder,
            ClassificationTarget target,
            string tableName,
            string columnName,
            string propertyName,
            string propertyValue) {
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var fullNameLiteral = target.ObjectExpression;

            var nameLiteral = stringMapping.GenerateSqlLiteral(propertyName);
            var schemaLiteral = target.SchemaExpression;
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
        private void AppendDropExtendedProperty(MigrationCommandListBuilder builder,ClassificationTarget target,string tableName,string columnName,string propertyName) {

            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var fullNameLiteral = target.ObjectExpression;
            var columnLiteral = stringMapping.GenerateSqlLiteral(columnName);
            var nameLiteral = stringMapping.GenerateSqlLiteral(propertyName);
            var schemaLiteral = target.SchemaExpression;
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
            ClassificationTarget target,
            string tableName,
            string columnName) {
            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var columnNameLiteral = stringMapping.GenerateSqlLiteral(columnName);

            // Without a schema, the object name is only known at run time and is passed as a parameter.
            var objectName = target.Schema is null ? "@__dc_object" : target.ObjectExpression;
            var parameters = target.Schema is null
                ? $", N'@__dc_object nvarchar(776)', @__dc_object = {target.ObjectExpression}"
                : "";

            // Kept on one line: the literal of a string with line breaks is split into CONCAT calls.
            var guard =
                "IF EXISTS (SELECT 1 FROM sys.sensitivity_classifications sc " +
                $"WHERE sc.major_id = OBJECT_ID({objectName}) " +
                $"AND sc.minor_id = COLUMNPROPERTY(OBJECT_ID({objectName}), {columnNameLiteral}, 'ColumnId')) " +
                "DROP SENSITIVITY CLASSIFICATION FROM";

            AppendSensitivityStatement(
                builder, BuildColumnStatement(target, guard, tableName, columnName, ";"), parameters);
        }

        /// <summary>
        /// Runs dynamic SQL, only on engines that know sensitivity classification.
        /// </summary>
        private void AppendSensitivityStatement(MigrationCommandListBuilder builder, string statementExpression, string parameters, string condition = "") {
            var variable = Uniquify("@__dc_stmt");

            builder.AppendLine(
                $"""
                IF ({DataClassificationColumns.SupportsSensitivityClassificationCondition}){condition}
                BEGIN
                    DECLARE {variable} nvarchar(max) = {statementExpression};
                    EXEC sys.sp_executesql {variable}{parameters};
                END
                """);
        }



        /// <summary>
        /// Adds SQL Server sensitivity classification. Converts C# rank enum to SQL keywords (LOW, MEDIUM, etc).
        /// Only runs on SQL Server 2019+ and Azure SQL.
        /// </summary>
        private void AppendSensitivityClassification(MigrationCommandListBuilder builder, ClassificationTarget target, string tableName, string columnName, string? label, string? informationType, string? rankString) {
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
                            $"Invalid DataClassification Rank '{rankString}' on '{GetTargetName(target.Schema, tableName, columnName)}'. " +
                            $"Allowed values: {DataClassificationConstants.GetAllowedRanksString()}.")
                    };
                }
            }


            var stringMapping = Dependencies.TypeMappingSource.GetMapping(typeof(string));

            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(label))
                parts.Add($"LABEL = {stringMapping.GenerateSqlLiteral(label)}");

            if (!string.IsNullOrWhiteSpace(informationType))
                parts.Add($"INFORMATION_TYPE = {stringMapping.GenerateSqlLiteral(informationType)}");

            if (!string.IsNullOrWhiteSpace(sqlRank))
                parts.Add($"RANK = {sqlRank}");

            if (parts.Count == 0)
                return;

            var statement = BuildColumnStatement(
                target, "ADD SENSITIVITY CLASSIFICATION TO", tableName, columnName,
                $" WITH ({string.Join(", ", parts)});");

            // SQL Server rejects sensitivity classification of computed columns; they keep the extended properties.
            // A column that does not exist still fails, instead of being skipped.
            var notComputed =
                $" AND ISNULL(COLUMNPROPERTY(OBJECT_ID({target.ObjectExpression}), " +
                $"{stringMapping.GenerateSqlLiteral(columnName)}, 'IsComputed'), 0) = 0";

            AppendSensitivityStatement(builder, statement, "", notComputed);
        }


        #endregion

        /// <summary>
        /// Runs on the untrimmed values, so that leading or trailing line breaks are rejected too.
        /// </summary>
        private static void ValidateControlCharacters(string targetName, string? label, string? informationType) {
            var error = DataClassificationValidator.GetControlCharacterError(targetName, "Label", label)
                        ?? DataClassificationValidator.GetControlCharacterError(targetName, "InformationType", informationType);

            if (error is not null)
                throw new DataClassificationException(error);
        }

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

            var error = DataClassificationValidator.GetLengthError(
                            targetName, "Label", label, DataClassificationConstants.MaxLabelLength)
                        ?? DataClassificationValidator.GetLengthError(
                            targetName, "InformationType", informationType,
                            DataClassificationConstants.MaxInformationTypeLength);

            if (error is not null)
                throw new DataClassificationException(error);
        }





    }
}
