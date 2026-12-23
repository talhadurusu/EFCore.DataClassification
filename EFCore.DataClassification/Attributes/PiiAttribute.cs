using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.Attributes {

    /// <summary>
    /// Personal data. Writes the label "Confidential - GDPR", the information type
    /// "Personal Data" (unless another is given) and the rank <see cref="SensitivityRank.Medium"/> (unless another is given).
    /// </summary>
    public sealed class PiiAttribute : DataClassificationAttribute {
        /// <param name="informationType">What kind of data the column holds.</param>
        /// <param name="rank">The sensitivity rank.</param>
        public PiiAttribute(string informationType = "Personal Data", SensitivityRank rank = SensitivityRank.Medium)
            : base("Confidential - GDPR", informationType, rank) {
        }
    }
}
