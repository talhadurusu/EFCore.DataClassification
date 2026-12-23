using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.Attributes {

    /// <summary>
    /// Financial data, such as account numbers, card numbers or salaries. Writes the label "Confidential", the information type
    /// "Financial" (unless another is given) and the rank <see cref="SensitivityRank.High"/> (unless another is given).
    /// </summary>
    public sealed class FinancialAttribute : DataClassificationAttribute {
        /// <param name="informationType">What kind of data the column holds.</param>
        /// <param name="rank">The sensitivity rank.</param>
        public FinancialAttribute(string informationType = "Financial", SensitivityRank rank = SensitivityRank.High)
            : base("Confidential", informationType, rank) {
        }
    }
}
