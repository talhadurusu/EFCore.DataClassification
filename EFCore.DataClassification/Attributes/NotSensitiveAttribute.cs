namespace EFCore.DataClassification.Attributes {

    /// <summary>
    /// Records that the column of this property holds nothing sensitive although its name suggests it.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public sealed class NotSensitiveAttribute : Attribute {
        /// <summary>Why the column holds nothing sensitive.</summary>
        public string Reason { get; }

        /// <param name="reason">Why the column holds nothing sensitive. Must not be empty.</param>
        public NotSensitiveAttribute(string reason) {
            Reason = reason;
        }
    }
}
