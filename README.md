# EFCore.DataClassification

Entity Framework Core 10 extension for SQL Server data classification (sensitivity labels) with automatic migration support.

## Quick Start

### 1. Add Reference

```bash
dotnet add reference ../EFCore.DataClassification/EFCore.DataClassification.csproj
```

### 2. Configure DbContext

```csharp
using EFCore.DataClassification.Extensions;

builder.Services.AddDbContext<AppDbContext>(options =>
{
    options
        .UseSqlServer(connectionString)
        .UseDataClassificationSqlServer();
});
```

### 3. Add Attributes to Your Entities

```csharp
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Models;

public class Customer
{
    public int Id { get; set; }
    
    [DataClassification("Contact", "Email Address", SensitivityRank.High)]
    public string? Email { get; set; }
    
    [DataClassification("Contact", "Phone Number", SensitivityRank.High)]
    public string? PhoneNumber { get; set; }
}
```

**Attribute parameters:** `(label, informationType, rank)`

**Valid ranks:** `None`, `Low`, `Medium`, `High`, `Critical`

Attributes are picked up when the model is finalized, so `OnModelCreating` needs no extra call.
`modelBuilder.UseDataClassification()` is only needed for a context that does not use
`UseDataClassificationSqlServer()` (for example the InMemory provider in tests).

### 4. Register Design-Time Services

`dotnet ef` needs the library's design-time services to write classification operations into migrations.
The startup project must reference the `Microsoft.EntityFrameworkCore.Design` package:

```bash
dotnet add package Microsoft.EntityFrameworkCore.Design --version 10.0.16
```

Then add this assembly attribute to any `.cs` file of the startup project (for example at the top of `Program.cs`, after the `using` directives):

```csharp
[assembly: Microsoft.EntityFrameworkCore.Design.DesignTimeServicesReference("EFCore.DataClassification.DesignTime.DataClassificationDesignTimeServices, EFCore.DataClassification")]
```

### 5. Create and Apply Migration

```bash
dotnet ef migrations add AddDataClassification
dotnet ef database update
```

**Done!** SQL Server sensitivity classification metadata is automatically generated.

## Usage

### Using Attributes

```csharp
[DataClassification("Label", "Information Type", SensitivityRank.High)]
public string Email { get; set; }
```

### Using Fluent API

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    base.OnModelCreating(modelBuilder);

    modelBuilder.Entity<User>()
        .Property(u => u.PhoneNumber)
        .HasDataClassification("Internal", "Phone Number", SensitivityRank.High);
}
```

The Fluent API always wins over the attribute, whatever the order of the calls.

### Default schema

A table without an explicit schema is looked up when the migration runs, the way SQL Server resolves
unqualified names: first in the default schema of the database user, then in `dbo`. For a table in any other
schema, configure it with `ToTable("Users", "sales")` or `HasDefaultSchema`.

## Your own labels

The library defines no labels: which labels, information types and ranks exist is the policy of your
organization. To keep them in one place, derive an attribute from `[DataClassification]`:

```csharp
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Models;

public sealed class RestrictedAttribute(string informationType)
    : DataClassificationAttribute("Acme Restricted", informationType, SensitivityRank.High);

public class Employee
{
    public int Id { get; set; }

    [Restricted("National ID")]
    public string NationalId { get; set; } = "";
}
```

It works everywhere `[DataClassification]` does. A property can have only one classification attribute; two of
them throw `DataClassificationException`.

## Complex types

Columns of EF Core complex types, including nested ones, are classified like any other column, with an
attribute on the property of the complex type or with the Fluent API:

```csharp
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;

modelBuilder.Entity<Customer>().ComplexProperty(c => c.Address, address =>
    address.Property(a => a.Street)
        .HasDataClassification("Confidential - GDPR", "Contact Info", SensitivityRank.Medium));
```

A complex, owned or entity type that is mapped to JSON has one column for the whole document, so a
classification of one of its properties cannot be applied to a column. Nothing is written for it, and the
search below reports it.

## Finding unclassified columns

A one-line unit test keeps columns that look sensitive from being added without a decision:

```csharp
using EFCore.DataClassification.Extensions;

context.Model.EnsureSensitiveColumnsClassified();
```

It needs the model only, no database, and throws `DataClassificationException` listing every column whose
column or property name looks sensitive (email, phone, IBAN, national ID, passport, birth date, address,
salary, credit card, password, person name; English, Dutch and Turkish) and that has no classification, and
every classified property without a column. `FindUnclassifiedSensitiveColumns()` returns the same as a list.
Nothing is checked or logged unless you call one of them.

The search is a heuristic: it helps, but it does not prove that nothing sensitive is left. Say why a column
is not sensitive, or adjust the rules:

```csharp
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;

modelBuilder.Entity<Shop>()
    .Property(s => s.Address)
    .IsNotSensitive("Public address of the shop");
// or on the property: [NotSensitive("Public address of the shop")]

var options = new UnclassifiedColumnOptions { Ignore = property => property.DeclaringType.ClrType == typeof(AuditLog) }
    .AddRule("Health", "BloodType", "Diagnosis");
options.RemoveRule("PersonName");

context.Model.EnsureSensitiveColumnsClassified(options);
```

A rank of `None` counts as classified when there is a label or information type.

## Drift detection

A database can differ from the model: a script that was not run, or a change made by hand. These calls
compare the two, separately for native classification and extended properties, and never write:

```csharp
using EFCore.DataClassification.Extensions;

var report = await context.Database.GetDataClassificationDriftAsync();
if (report.HasDrift)
    Console.WriteLine(report);

// Or throw DataClassificationException on any difference, for example after a deployment:
await context.Database.EnsureNoDataClassificationDriftAsync();
```

- `Missing`, `Changed` and `Unexpected` classifications, and tables or columns of the model that do not exist.
- Unexpected classifications are reported for tables of the model; `GetDataClassificationDriftAsync(includeTablesOutsideModel: true)`
  reports them for all tables.
- On SQL Server 2017 only extended properties are compared, and `NativeClassificationSupported` is `false`.
- The database user needs `VIEW DEFINITION` and, where native classification exists,
  `VIEW ANY SENSITIVITY CLASSIFICATION` on the database. Without them an exception is thrown, because SQL Server
  would hide metadata.
- Inside a transaction, the changes that the transaction has not committed yet are included.

`context.Database.GetDataClassificationsAsync()` reads the classified columns of the database.

## Reporting endpoints

The `EFCore.DataClassification.Reporting` package adds ASP.NET Core endpoints:

```csharp
app.MapDataClassificationReports<AppDbContext>("/api/data-classifications", "ClassificationMetadata");
```

| GET | Returns |
|---|---|
| `/api/data-classifications` | Classified columns as JSON |
| `/api/data-classifications/csv` | The same as CSV (UTF-8 with byte order mark, spreadsheet formulas defused) |
| `/api/data-classifications/summary` | Numbers per rank and information type |
| `/api/data-classifications/drift` | The drift report |

The endpoints describe where sensitive data is stored, so they require authorization: the named policy, or
the default policy when none is given. Opening them is an explicit choice:

```csharp
app.MapDataClassificationReports<AppDbContext>().AllowAnonymous();
```

## How It Works

1. **Mark properties** with `[DataClassification]` attribute or Fluent API
2. **Model building** applies the attributes as annotations to EF Core metadata
3. **Migrations** automatically generate classification operations when columns are added, removed, renamed, or altered
4. **SQL generation** creates both:
   - Extended properties (works on all SQL Server versions)
   - Native sensitivity classification (SQL Server 2019+)

The library automatically handles:
- Operation ordering (removes before drops, creates after renames/alters)
- SQL Server version detection (adapts behavior for 2017 vs 2019+)
- Validation (rank values, label lengths)

## Requirements

- **.NET 10.0**
- **SQL Server 2017+**
  - SQL Server 2019 & Azure SQL: Full support (Native Classification + Extended Properties)
  - SQL Server 2017: Extended Properties only (classification commands safely skipped)
  - Computed columns: Extended Properties only, because SQL Server does not support native classification of them
- **Entity Framework Core 10** (`Microsoft.EntityFrameworkCore.SqlServer` 10.0.x)

Use version 1.x for .NET 8 and Entity Framework Core 8. See the
[changelog](https://github.com/talhadurusu/EFCore.DataClassification/blob/master/CHANGELOG.md) before upgrading.

## Features

- ✅ **Declarative Configuration** - Attributes or Fluent API
- ✅ **Automatic SQL Generation** - Native classification + extended properties
- ✅ **Migration-Aware** - Syncs with schema changes automatically
- ✅ **Version Compatibility** - Auto-detects SQL Server version
- ✅ **Validation** - Built-in validation with clear error messages
- ✅ **Drift Detection** - Compares the model with the database

## Migration Operations

The library generates custom migration operations:

- `AddDataClassification` - Adds classification to a column
- `DropDataClassification` - Removes classification from a column

These operations are automatically ordered correctly:
- Remove operations run **before** column drops/alters
- Create operations run **after** column alters
- In the generated SQL, both run **after** all renames of the migration, whatever their place in the migration
  file. After a classification has changed, `sp_rename` in the same transaction can block until it times out.

SQL Server has the same problem when a classified column or table is dropped and something else is renamed in
the same transaction. The order of your own operations is not changed. Instead, `dotnet ef migrations add` prints a
warning for such a migration. Split it into two: first the rename, then the drop.

## Error Handling

Invalid configuration throws `DataClassificationException` with clear messages:
- Undefined rank values
- Label/information type too long (max 128 chars)
- Label/information type containing control characters, including line breaks

## Projects

- **`EFCore.DataClassification`** - Core library
- **`EFCore.DataClassification.Reporting`** - ASP.NET Core reporting endpoints
- **`EFCore.DataClassification.Tests`** - Unit tests (no database needed)
- **`EFCore.DataClassification.IntegrationTests`** - Tests against SQL Server in Docker
- **`EFCore.DataClassification.WebApi`** - Example Web API with sample entities

## Example Web API

The `EFCore.DataClassification.WebApi` project demonstrates:
- Configuration in `Program.cs` and `AppDbContext`
- Classified entities (`User`, `Admin`) and an unclassified one (`Game`)
- The reporting endpoints under `/api/data-classifications`, and `/api/data-classifications/unclassified`
- Global exception handling

These endpoints describe where sensitive data is stored. In Development they are open. Elsewhere they
require an authenticated user, and the example issues no tokens: plug in your own authentication.

Run the example:
```bash
dotnet run --project EFCore.DataClassification.WebApi
```

## Testing

Run tests:
```bash
dotnet test
```

Test suite includes:
- Attribute and extension tests
- SQL generator tests
- Migration model differ tests (ordering, edge cases)
- T-SQL syntax checks of the generated commands
- Complex types, unclassified column search, drift comparison and reporting endpoints
- Integration tests against SQL Server

The SQL Server tests need Docker and are skipped without it. Set `REQUIRE_SQLSERVER_TESTS=true` to make
them fail instead, as CI does.

## License

MIT License
