using EFCore.DataClassification.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Models {

    /// <summary>
    /// Configures which columns are reported as looking sensitive.
    /// </summary>
    /// <remarks>
    /// The default rules are "Email", "Phone", "Iban", "NationalId", "Passport", "BirthDate", "Address",
    /// "Salary", "CreditCard", "Password" and "PersonName", with English, Dutch and Turkish column names.
    /// Names are compared word by word ("HomeAddress", "home_address"), ignoring case and accents.
    /// </remarks>
    public sealed class UnclassifiedColumnOptions {
        internal List<SensitiveNameRule> Rules { get; } = SensitiveNameRules.CreateDefaults();

        /// <summary>
        /// Properties for which this returns <c>true</c> are not reported.
        /// </summary>
        public Func<IReadOnlyProperty, bool>? Ignore { get; set; }

        /// <summary>
        /// Adds names that make a column look sensitive. A name can consist of several words, such as "BloodType".
        /// </summary>
        /// <param name="rule">Name of the rule, as reported in the findings.</param>
        /// <param name="names">Column or property names.</param>
        /// <exception cref="ArgumentException">The rule name or one of the names is empty, or no name is given.</exception>
        public UnclassifiedColumnOptions AddRule(string rule, params string[] names) {
            ArgumentException.ThrowIfNullOrWhiteSpace(rule);

            var normalized = names.Select(SensitiveNameRules.Normalize).ToHashSet(StringComparer.Ordinal);
            if (normalized.Count == 0 || normalized.Contains(string.Empty))
                throw new ArgumentException("At least one name is required, and no name may be empty.", nameof(names));

            Rules.Add(new SensitiveNameRule(rule, normalized, IsDefault: false, AppliesToDates: true));
            return this;
        }

        /// <summary>
        /// Removes every rule with this name.
        /// </summary>
        /// <returns><c>true</c> if a rule was removed.</returns>
        public bool RemoveRule(string rule)
            => Rules.RemoveAll(r => r.Name.Equals(rule, StringComparison.OrdinalIgnoreCase)) > 0;
    }
}
