using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.Attributes {

    /// <summary>
    /// Passwords, keys, tokens and other secrets that give access. Writes the label "Highly Confidential", the information type
    /// "Credentials" (unless another is given) and the rank <see cref="SensitivityRank.Critical"/> (unless another is given).
    /// </summary>
    public sealed class CredentialsAttribute : DataClassificationAttribute {
        /// <param name="informationType">What kind of data the column holds.</param>
        /// <param name="rank">The sensitivity rank.</param>
        public CredentialsAttribute(string informationType = "Credentials", SensitivityRank rank = SensitivityRank.Critical)
            : base("Highly Confidential", informationType, rank) {
        }
    }
}
