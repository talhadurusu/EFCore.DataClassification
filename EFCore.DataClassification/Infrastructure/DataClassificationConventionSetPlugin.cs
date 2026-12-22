using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;

namespace EFCore.DataClassification.Infrastructure {
    internal sealed class DataClassificationConventionSetPlugin : IConventionSetPlugin {
        public ConventionSet ModifyConventions(ConventionSet conventionSet) {
            conventionSet.ModelFinalizingConventions.Add(new DataClassificationConvention());
            return conventionSet;
        }
    }
}
