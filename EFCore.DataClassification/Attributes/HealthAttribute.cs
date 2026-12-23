using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.Attributes {

    /// <summary>
    /// Health data, a special category under the GDPR. Writes the label "Highly Confidential - GDPR", the information type
    /// "Health" (unless another is given) and the rank <see cref="SensitivityRank.High"/> (unless another is given).
    /// </summary>
    public sealed class HealthAttribute : DataClassificationAttribute {
        /// <param name="informationType">What kind of data the column holds.</param>
        /// <param name="rank">The sensitivity rank.</param>
        public HealthAttribute(string informationType = "Health", SensitivityRank rank = SensitivityRank.High)
            : base("Highly Confidential - GDPR", informationType, rank) {
        }
    }
}
