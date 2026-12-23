using System.Globalization;
using System.Text;

namespace EFCore.DataClassification.Infrastructure {
    /// <summary>
    /// Names that are compared with whole words of column and property names.
    /// </summary>
    /// <param name="Name">The rule name.</param>
    /// <param name="Names">Normalized names, see <see cref="SensitiveNameRules.Normalize"/>.</param>
    /// <param name="IsDefault">Default rules ignore names that describe metadata, such as "EmailCount".</param>
    /// <param name="AppliesToDates">Whether a date or time column can be sensitive under this rule.</param>
    internal sealed record SensitiveNameRule(string Name, HashSet<string> Names, bool IsDefault, bool AppliesToDates);

    internal static class SensitiveNameRules {

        /// <summary>
        /// Words after a match which say that the column describes the data instead of holding it.
        /// </summary>
        private static readonly HashSet<string> MetadataWords = new(StringComparer.Ordinal) {
            "attempts", "count", "format", "length", "status", "template", "type"
        };

        public static List<SensitiveNameRule> CreateDefaults() => new() {
            Rule("Email", "email emailaddress mailaddress emailadres mailadres eposta epostaadresi epostasi"),
            Rule("Phone", "phone phonenumber phoneno telephone telephonenumber mobilenumber mobilephone " +
                          "telefoon telefoonnummer mobielnummer gsm gsmnummer telefon telefonno telefonnumarasi " +
                          "telefonu ceptelefonu"),
            Rule("Iban", "iban ibannumber ibanno bankaccount bankaccountnumber rekeningnummer"),
            Rule("NationalId", "ssn socialsecurity socialsecuritynumber nationalid nationalidnumber bsn " +
                               "burgerservicenummer rijksregisternummer rijksregisternr insz niss tckimlik " +
                               "tckimlikno kimlikno kimliknumarasi"),
            Rule("Passport", "passport passportnumber passportno paspoort paspoortnummer pasaport pasaportno " +
                             "pasaportnumarasi"),
            Rule("BirthDate", "birthdate birthday dateofbirth dob geboortedatum dogumtarihi", appliesToDates: true),
            Rule("Address", "address homeaddress streetaddress adres adresi woonadres thuisadres postadres"),
            Rule("Salary", "salary salaris loon maas maasi"),
            Rule("CreditCard", "creditcard creditcardnumber cardnumber cvv cvc kaartnummer kredikarti kredikartino"),
            Rule("Password", "password passwordhash passwd pwd pin pincode wachtwoord sifre parola"),
            Rule("PersonName", "firstname lastname middlename surname fullname voornaam achternaam familienaam " +
                               "soyad soyadi")
        };

        /// <summary>
        /// The words of a name joined together, lower case and without accents.
        /// </summary>
        public static string Normalize(string name) => string.Concat(Split(name));

        /// <summary>
        /// Whether a run of whole words in <paramref name="name"/> is one of the names of the rule.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="name">A column or property name.</param>
        /// <param name="isNumberOrGuid">Such a column with a name like "AddressId" holds a reference.</param>
        public static bool Matches(SensitiveNameRule rule, string name, bool isNumberOrGuid) {
            var words = Split(name);

            for (var start = 0; start < words.Count; start++) {
                var candidate = string.Empty;

                for (var end = start; end < words.Count; end++) {
                    candidate += words[end];

                    if (!Contains(rule, candidate))
                        continue;

                    var rest = words.Skip(end + 1);
                    if (rule.IsDefault && rest.Any(w => MetadataWords.Contains(w) || (isNumberOrGuid && w == "id")))
                        continue;

                    return true;
                }
            }

            return false;
        }

        private static bool Contains(SensitiveNameRule rule, string candidate)
            => rule.Names.Contains(candidate)
               // Plurals: "PhoneNumbers", "Addresses".
               || (candidate.EndsWith('s') && rule.Names.Contains(candidate[..^1]))
               || (candidate.EndsWith("sses", StringComparison.Ordinal) && rule.Names.Contains(candidate[..^2]));

        /// <summary>
        /// Splits PascalCase, camelCase, snake_case and digits into folded words.
        /// </summary>
        private static List<string> Split(string name) {
            var text = name.Normalize(NormalizationForm.FormC);
            var words = new List<string>();
            var start = 0;

            for (var i = 0; i <= text.Length; i++) {
                if (i < text.Length && !IsSeparator(text[i]) && !(i > start && StartsWord(text, i)))
                    continue;

                if (i > start)
                    words.Add(Fold(text[start..i]));

                start = i < text.Length && IsSeparator(text[i]) ? i + 1 : i;
            }

            return words;
        }

        private static bool IsSeparator(char c)
            => !char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark;

        private static bool StartsWord(string text, int i) {
            char previous = text[i - 1], current = text[i];

            if (char.IsDigit(previous) != char.IsDigit(current))
                return true;

            if (!char.IsUpper(current))
                return false;

            // "homeAddress", and the last capital of an acronym: "IBANNumber".
            return !char.IsUpper(previous) || (i + 1 < text.Length && char.IsLower(text[i + 1]));
        }

        /// <summary>
        /// Removes accents and lowers the case independently of the culture. The Turkish dotless i
        /// does not decompose, so it is replaced; the dotted capital I loses its dot with the accents.
        /// </summary>
        private static string Fold(string word) {
            var builder = new StringBuilder(word.Length);

            foreach (var c in word.Normalize(NormalizationForm.FormD)) {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    builder.Append(c == 'ı' ? 'i' : char.ToLowerInvariant(c));
            }

            return builder.ToString();
        }

        private static SensitiveNameRule Rule(string name, string names, bool appliesToDates = false)
            => new(name, names.Split(' ').ToHashSet(StringComparer.Ordinal), IsDefault: true, appliesToDates);
    }
}
