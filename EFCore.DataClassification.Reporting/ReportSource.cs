using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.Reporting {
    /// <summary>
    /// Where the endpoints get their data. Tests register their own.
    /// </summary>
    internal interface IReportSource {
        Task<IReadOnlyList<DatabaseColumnClassification>> GetClassificationsAsync(
            DbContext context, CancellationToken cancellationToken);

        Task<DataClassificationDriftReport> GetDriftAsync(DbContext context, CancellationToken cancellationToken);
    }

    internal sealed class DatabaseReportSource : IReportSource {
        public static readonly DatabaseReportSource Instance = new();

        public Task<IReadOnlyList<DatabaseColumnClassification>> GetClassificationsAsync(
            DbContext context, CancellationToken cancellationToken)
            => context.Database.GetDataClassificationsAsync(cancellationToken);

        public Task<DataClassificationDriftReport> GetDriftAsync(DbContext context, CancellationToken cancellationToken)
            => context.Database.GetDataClassificationDriftAsync(cancellationToken);
    }
}
