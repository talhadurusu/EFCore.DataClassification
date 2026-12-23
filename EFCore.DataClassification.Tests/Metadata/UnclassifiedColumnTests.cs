using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Tests.Metadata;

/// <summary>
/// Search for columns that look sensitive but are not classified.
/// </summary>
public class UnclassifiedColumnTests {
    [Theory]
    [InlineData("Email", "Email")]
    [InlineData("eMail", "Email")]
    [InlineData("EMAIL_ADDRESS", "Email")]
    [InlineData("work_email2", "Email")]
    [InlineData("EmailAdres", "Email")]
    [InlineData("EPosta", "Email")]
    [InlineData("PhoneNumbers", "Phone")]
    [InlineData("TelefoonNummer", "Phone")]
    [InlineData("CepTelefonu", "Phone")]
    [InlineData("IBAN", "Iban")]
    [InlineData("IBANNumber", "Iban")]
    [InlineData("IBANs", "Iban")]
    [InlineData("SSN", "NationalId")]
    [InlineData("SSNEncrypted", "NationalId")]
    [InlineData("BsnNummer", "NationalId")]
    [InlineData("Rijksregisternummer", "NationalId")]
    [InlineData("TCKimlikNo", "NationalId")]
    [InlineData("tc_kimlik", "NationalId")]
    [InlineData("PassportNo", "Passport")]
    [InlineData("Geboortedatum", "BirthDate")]
    [InlineData("DoğumTarihi", "BirthDate")]
    [InlineData("date_of_birth", "BirthDate")]
    [InlineData("Addresses", "Address")]
    [InlineData("EvAdresi", "Address")]
    [InlineData("Salaris", "Salary")]
    [InlineData("MAAŞ", "Salary")]
    [InlineData("PasswordHash", "Password")]
    [InlineData("Wachtwoord", "Password")]
    [InlineData("ŞİFRE", "Password")]
    [InlineData("şifre", "Password")]
    [InlineData("Sifre", "Password")]
    [InlineData("credit_card_number", "CreditCard")]
    [InlineData("Voornaam", "PersonName")]
    public void SensitiveNames_AreFound(string column, string rule) {
        var model = Column<string>(column);

        var finding = Assert.Single(model.FindUnclassifiedSensitiveColumns());

        Assert.Equal(rule, finding.Rule);
        Assert.Equal(column, finding.Column);
        Assert.Equal(("Row", "Value", "Rows"), (finding.Entity, finding.Property, finding.Table));
    }

    [Theory]
    [InlineData("Phonetic")]
    [InlineData("Description")]
    [InlineData("Pinterest")]
    [InlineData("Shipping")]
    [InlineData("Emailed")]
    [InlineData("Pines")]
    [InlineData("Maaslandroute")]
    [InlineData("UserName")]
    [InlineData("EmailTemplate")]
    [InlineData("AddressType")]
    [InlineData("FailedPasswordCount")]
    public void UnrelatedNames_AreNotFound(string column) {
        Assert.Empty(Column<string>(column).FindUnclassifiedSensitiveColumns());
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("az-Latn-AZ")]
    public void Matching_DoesNotDependOnTheCurrentCulture(string culture) {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try {
            Assert.Equal("Iban", Assert.Single(Column<string>("IBAN").FindUnclassifiedSensitiveColumns()).Rule);
        } finally {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ColumnName_AndPropertyName_AreBothChecked() {
        var renamedColumn = TestModel.Build(mb => mb.Entity<Row>().ToTable("Rows")
            .Property(r => r.Value).HasColumnName("Iban"));
        var renamedProperty = TestModel.Build(mb => mb.Entity<Named>().Property(n => n.Email).HasColumnName("c17"));

        Assert.Equal("Iban", Assert.Single(renamedColumn.FindUnclassifiedSensitiveColumns()).Rule);
        Assert.Equal("Email", Assert.Single(renamedProperty.FindUnclassifiedSensitiveColumns()).Rule);
    }

    [Fact]
    public void BooleanColumns_AreNotReported() {
        var model = TestModel.Build(mb => mb.Entity<Flags>());

        Assert.Empty(model.FindUnclassifiedSensitiveColumns());
    }

    [Fact]
    public void SurrogateKeys_AreNotReported_ButNaturalKeysAndReferencesToThemAre() {
        var model = TestModel.Build(mb => {
            mb.Entity<Person>().HasKey(p => p.Ssn);
            mb.Entity<Citizen>().HasKey(c => c.Bsn);
            mb.Entity<Mail>().HasKey(m => m.EmailId);
            // Numeric references: to a surrogate key, and to a national ID number.
            mb.Entity<Mail>().HasOne<Phone>().WithMany().HasForeignKey(m => m.Address);
            mb.Entity<Mail>().HasOne<Citizen>().WithMany().HasForeignKey(m => m.OwnerBsn);
            mb.Entity<Phone>();
        });

        Assert.Equal(
            new[] { "Citizen.Bsn", "Mail.OwnerBsn", "Person.Ssn" },
            model.FindUnclassifiedSensitiveColumns().Select(f => $"{f.Entity}.{f.Property}"));
    }

    [Fact]
    public void DateColumns_AreOnlyReportedAsBirthDate_UnlessARuleIsAdded() {
        var model = TestModel.Build(mb => mb.Entity<Dates>());

        Assert.Equal(new[] { "BirthDate" }, model.FindUnclassifiedSensitiveColumns().Select(f => f.Property));

        var options = new UnclassifiedColumnOptions().AddRule("Audit", "password change");
        Assert.Equal(
            new[] { "BirthDate", "LastPasswordChangeUtc" },
            model.FindUnclassifiedSensitiveColumns(options).Select(f => f.Property));
    }

    [Fact]
    public void ClassifiedColumns_AndRankNoneWithALabel_AreNotReported() {
        var model = TestModel.Build(mb => mb.Entity<Row>().Property(r => r.Value).HasColumnName("Email")
            .HasDataClassification("Public", "", SensitivityRank.None));

        Assert.Empty(model.FindUnclassifiedSensitiveColumns());
    }

    [Fact]
    public void RankNoneWithoutLabelOrType_IsNotAClassification() {
        var model = TestModel.Build(mb => mb.Entity<Row>().Property(r => r.Value).HasColumnName("Email")
            .HasDataClassification("", "", SensitivityRank.None));

        Assert.Single(model.FindUnclassifiedSensitiveColumns());
    }

    [Fact]
    public void NotSensitive_ByAttributeOrFluently_IsNotReported() {
        var model = TestModel.Build(mb => {
            mb.Entity<OptedOut>().Property(o => o.Phone).IsNotSensitive("The switchboard number");
            mb.Entity<OptedOut>().ComplexProperty(o => o.Office, office =>
                office.Property(x => x.Address).IsNotSensitive("Our own office"));
        });

        Assert.Empty(model.FindUnclassifiedSensitiveColumns());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void NotSensitive_RequiresAReason(string reason) {
        var fluent = Assert.Throws<DataClassificationException>(() => TestModel.Build(mb =>
            mb.Entity<Row>().Property(r => r.Value).IsNotSensitive(reason)));
        var complex = Assert.Throws<DataClassificationException>(() => TestModel.Build(mb =>
            mb.Entity<OptedOut>().ComplexProperty(o => o.Office, office =>
                office.Property(x => x.Address).IsNotSensitive(reason))));

        Assert.Contains("Row.Value", fluent.Message);
        Assert.Contains("OptedOut.Office.Address", complex.Message);
    }

    [Fact]
    public void NotSensitiveAttribute_RequiresAReason() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<NoReason>()));

        Assert.Contains("NoReason.Email", exception.Message);
    }

    [Fact]
    public void SharedColumn_NeedsAnOptOutOnEveryProperty() {
        static void Configure(ModelBuilder mb, bool both) {
            mb.Entity<Base>();
            var alpha = mb.Entity<Alpha>().Property(a => a.Email).HasColumnName("Email");
            var beta = mb.Entity<Beta>().Property(b => b.Email).HasColumnName("Email");
            alpha.IsNotSensitive("Role address");
            if (both)
                beta.IsNotSensitive("Role address");
        }

        var one = TestModel.Build(mb => Configure(mb, false)).FindUnclassifiedSensitiveColumns();
        var both = TestModel.Build(mb => Configure(mb, true)).FindUnclassifiedSensitiveColumns();

        Assert.Equal("Beta", Assert.Single(one).Entity);
        Assert.Empty(both);
    }

    [Fact]
    public void Options_AddRules_RemoveDefaultRules_AndIgnoreProperties() {
        var model = TestModel.Build(mb => mb.Entity<Custom>());

        var options = new UnclassifiedColumnOptions { Ignore = p => p.Name == "Phone" }
            .AddRule("Health", "BloodType");
        Assert.True(options.RemoveRule("email"));
        Assert.False(options.RemoveRule("Email"));

        var finding = Assert.Single(model.FindUnclassifiedSensitiveColumns(options));
        Assert.Equal(("blood_type", "Health"), (finding.Column, finding.Rule));
        Assert.Equal(
            new[] { "Email", "Phone" },
            model.FindUnclassifiedSensitiveColumns().Select(f => f.Property));
    }

    [Fact]
    public void AddRule_RejectsEmptyNames() {
        Assert.Throws<ArgumentException>(() => new UnclassifiedColumnOptions().AddRule("x"));
        Assert.Throws<ArgumentException>(() => new UnclassifiedColumnOptions().AddRule("x", "_"));
        Assert.Throws<ArgumentException>(() => new UnclassifiedColumnOptions().AddRule(" ", "name"));
    }

    [Fact]
    public void ComplexTypeColumns_AreReportedWithTheirPath() {
        var model = TestModel.Build(mb => mb.Entity<OptedOut>(b => {
            b.ToTable("Sites", "crm");
            b.Ignore(o => o.Phone);
            b.ComplexProperty(o => o.Office);
        }));

        var finding = Assert.Single(model.FindUnclassifiedSensitiveColumns());

        Assert.Equal(
            new SensitiveColumnFinding("OptedOut", "Office.Address", "crm", "Sites", "Office_Address", "Address"),
            finding);
    }

    [Fact]
    public void ClassificationWithoutAColumn_IsReported_ForJson() {
        var model = TestModel.Build(mb => {
            mb.Entity<JsonHolder>().ComplexProperty(h => h.Complex, c => c.ToJson());
            mb.Entity<JsonHolder>().OwnsOne(h => h.Owned, o => o.ToJson());
        });

        var findings = model.FindUnclassifiedSensitiveColumns();

        Assert.Equal(2, findings.Count);
        Assert.All(findings, f => Assert.Equal((null, null, "JsonHolder"), (f.Rule, f.Column, f.Table)));
        Assert.Equal(
            new[] { "JsonHolder.Complex.Value", "Secret.Value" },
            findings.Select(f => $"{f.Entity}.{f.Property}").Order(StringComparer.Ordinal));
        Assert.Empty(model.FindUnclassifiedSensitiveColumns(new UnclassifiedColumnOptions { Ignore = p => p.Name == "Value" }));
    }

    [Fact]
    public void Ensure_ThrowsListingEveryFinding_AndPassesWhenThereIsNone() {
        var model = TestModel.Build(mb => mb.Entity<Custom>());

        var exception = Assert.Throws<DataClassificationException>(() => model.EnsureSensitiveColumnsClassified());

        Assert.Contains("2 column(s)", exception.Message);
        Assert.Contains("Custom.Email (column Custom.Email) looks sensitive (rule Email)", exception.Message);
        Assert.Contains("Custom.Phone (column Custom.Phone) looks sensitive (rule Phone)", exception.Message);

        model.EnsureSensitiveColumnsClassified(new UnclassifiedColumnOptions { Ignore = _ => true });
    }

    [Fact]
    public void RuntimeModel_OfAContext_GivesTheSameFindings() {
        var builder = new DbContextOptionsBuilder<RuntimeContext>();
        builder.UseSqlServer("Server=.;Database=Dummy").UseDataClassificationSqlServer();
        using var context = new RuntimeContext(builder.Options);

        var finding = Assert.Single(context.Model.FindUnclassifiedSensitiveColumns());

        Assert.Equal("Phone", finding.Property);
    }

    private static IModel Column<T>(string column)
        => TestModel.Build(mb => mb.Entity<Row>().ToTable("Rows").Property(r => r.Value).HasColumnName(column));

    private class RuntimeContext(DbContextOptions<RuntimeContext> options) : DbContext(options) {
        protected override void OnModelCreating(ModelBuilder modelBuilder) {
            modelBuilder.Entity<Custom>().Property(c => c.Email).IsNotSensitive("Shared inbox");
            modelBuilder.Entity<Custom>().Ignore(c => c.BloodType);
        }
    }

    private class Row {
        public int Id { get; set; }
        public string Value { get; set; } = "";
    }

    private class Named {
        public int Id { get; set; }
        public string Email { get; set; } = "";
    }

    private class Flags {
        public int Id { get; set; }
        public bool EmailConfirmed { get; set; }
        public bool? HasPassword { get; set; }
    }

    private class Person {
        public string Ssn { get; set; } = "";
    }

    private class Citizen {
        public int Bsn { get; set; }
    }

    private class Mail {
        public int EmailId { get; set; }
        public Guid Address { get; set; }
        public int OwnerBsn { get; set; }
    }

    private class Phone {
        public Guid Id { get; set; }
    }

    private class Dates {
        public int Id { get; set; }
        public DateOnly BirthDate { get; set; }
        public DateTime LastPasswordChangeUtc { get; set; }
        public DateTimeOffset? EmailSent { get; set; }
    }

    private class OptedOut {
        public int Id { get; set; }
        public string Phone { get; set; } = "";
        public Office Office { get; set; } = new();
    }

    private class Office {
        public string Address { get; set; } = "";
    }

    private class NoReason {
        public int Id { get; set; }
        [NotSensitive(" ")] public string Email { get; set; } = "";
    }

    private class Base {
        public int Id { get; set; }
    }

    private class Alpha : Base {
        public string? Email { get; set; }
    }

    private class Beta : Base {
        public string? Email { get; set; }
    }

    private class Custom {
        public int Id { get; set; }
        public string Email { get; set; } = "";
        public string Phone { get; set; } = "";
        [Column("blood_type")] public string BloodType { get; set; } = "";
    }

    private class JsonHolder {
        public int Id { get; set; }
        public Secret Complex { get; set; } = new();
        public Secret Owned { get; set; } = new();
    }

    private class Secret {
        [DataClassification("Secret", "Login", SensitivityRank.Critical)] public string Value { get; set; } = "";
    }
}
