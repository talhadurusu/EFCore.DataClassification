# Changelog

## 2.0.0

### Added

- Classification of complex type columns, including nested ones, by attribute, by `UseDataClassification()` and
  with `HasDataClassification` on complex type properties. Earlier versions ignored these silently, so the next
  migration can contain classification operations for them.
- Documented how to derive attributes from `[DataClassification]` for the labels of an organization.
- `FindUnclassifiedSensitiveColumns` and `EnsureSensitiveColumnsClassified` on the model, with
  `[NotSensitive("reason")]` and `IsNotSensitive("reason")` as opt-out.
- Drift detection: `GetDataClassificationDriftAsync` and `EnsureNoDataClassificationDriftAsync`, and
  `GetDataClassificationsAsync` to read the classification of a database.
- A warning when a migration drops a classified column or table and also renames something, which can block on
  SQL Server.
- New package `EFCore.DataClassification.Reporting` with endpoints for JSON, CSV, summary and drift.
- The example Web API uses these endpoints. They replace its own controller: the routes moved from
  `/api/DataClassification/...` to `/api/data-classifications`, the by-rank, by-table, by-information-type,
  JSON download and extended-properties routes are gone, and the CSV is comma separated.

### Breaking changes

- Requires .NET 10 and Entity Framework Core 10. Projects on .NET 8 / EF Core 8 stay on 1.x.
- Two different classification attributes on one property throw `DataClassificationException` (before:
  `AmbiguousMatchException`).
- The Fluent API now always wins over the `[DataClassification]` attribute, whatever the order of the calls.
  If a property is classified with the Fluent API, no part of its attribute is used.
- Attributes are applied automatically when `UseDataClassificationSqlServer()` is used, including entities that
  were configured after `UseDataClassification()`. The next migration can therefore contain classification
  operations that were not generated before.
- Stricter validation while the model is built: a label or information type longer than 128 characters or with
  control characters (including line breaks), or an undefined `SensitivityRank`, throws
  `DataClassificationException`. SQL generation rejects control characters too.
- Operations without a schema no longer assume `dbo`. The table is looked up when the SQL runs, the way SQL Server
  resolves unqualified names: first the default schema of the user, then `dbo`.

### Fixes since 1.1.0

- Native sensitivity classification is applied on Azure SQL Database and Azure SQL Managed Instance.
- Classifying a computed column no longer makes the migration fail. SQL Server has no native classification for
  computed columns, so they get the extended properties only.
- Renaming a classified column no longer blocks until the command times out, which happened when SQL Server had no
  cached plan for `sp_rename`. Existing migrations do not have to be changed.
- Classification is kept when a computed column is rebuilt.
- Columns shared by types in a TPH hierarchy use the classified property with the highest rank.
- A table and column renamed in the same migration no longer remove metadata under the old table name.
- Removing classification works for table names that contain dots or brackets.
- Scripts that put several classification operations into one batch no longer declare a variable twice.
- The example Web API reads the extended properties under their real names, writes the CSV byte order mark,
  keeps the `DbContext` connection alive and requires authentication for its metadata endpoints outside
  Development.
- Documented how to register the design-time services.

### Upgrading

Earlier versions could silently miss metadata, for example on entities configured after
`UseDataClassification()`. If the model snapshot already contains such a classification, EF Core sees no
difference and the next migration stays empty. Add a migration by hand that writes it:

```csharp
using EFCore.DataClassification.Extensions;

protected override void Up(MigrationBuilder migrationBuilder)
{
    migrationBuilder.AddDataClassification(
        table: "Users",
        column: "Email",
        label: "Contact",
        informationType: "Email Address",
        rank: "High");
}
```
