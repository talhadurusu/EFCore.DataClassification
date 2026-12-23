using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Infrastructure;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Extensions {
    public static class DatabaseFacadeExtensions {

        /// <summary>
        /// Reads the classified columns of all tables of a SQL Server database. Nothing is written.
        /// </summary>
        /// <remarks>
        /// The database user needs VIEW DEFINITION and VIEW ANY SENSITIVITY CLASSIFICATION. Do not call it in a
        /// transaction that has changed a classification: SQL Server can block on that change until the command times out.
        /// </remarks>
        /// <exception cref="DataClassificationException">
        /// The provider is not SQL Server, or the user is missing a permission.
        /// </exception>
        public static async Task<IReadOnlyList<DatabaseColumnClassification>> GetDataClassificationsAsync(
            this DatabaseFacade database, CancellationToken cancellationToken = default)
            => (await DatabaseClassificationReader.ReadAsync(database, cancellationToken)).Classifications;

        /// <summary>
        /// Compares the classification of the model with that of the database. Unexpected classifications
        /// are reported for tables of the model only. Nothing is written.
        /// </summary>
        /// <inheritdoc cref="GetDataClassificationDriftAsync(DatabaseFacade, bool, CancellationToken)"/>
        public static Task<DataClassificationDriftReport> GetDataClassificationDriftAsync(
            this DatabaseFacade database, CancellationToken cancellationToken = default)
            => database.GetDataClassificationDriftAsync(includeTablesOutsideModel: false, cancellationToken);

        /// <summary>
        /// Compares the classification of the model with that of the database. Nothing is written.
        /// </summary>
        /// <remarks>
        /// The database user needs VIEW DEFINITION and VIEW ANY SENSITIVITY CLASSIFICATION. Do not call it in a
        /// transaction that has changed a classification: SQL Server can block on that change until the command times out.
        /// </remarks>
        /// <param name="database">The database of a context that uses SQL Server.</param>
        /// <param name="includeTablesOutsideModel">
        /// Also report classifications of tables that are not in the model as unexpected.
        /// </param>
        /// <param name="cancellationToken">Cancels the queries.</param>
        /// <exception cref="DataClassificationException">
        /// The provider is not SQL Server, or the user is missing a permission.
        /// </exception>
        public static async Task<DataClassificationDriftReport> GetDataClassificationDriftAsync(
            this DatabaseFacade database, bool includeTablesOutsideModel, CancellationToken cancellationToken = default) {
            var context = DatabaseClassificationReader.GetSqlServerContext(database);
            var tables = DataClassificationDriftComparer.GetTables(context.Model.GetRelationalModel());
            var snapshot = await DatabaseClassificationReader.ReadAsync(database, cancellationToken);

            return DataClassificationDriftComparer.Compare(tables, snapshot, includeTablesOutsideModel);
        }

        /// <summary>
        /// Throws when <see cref="GetDataClassificationDriftAsync(DatabaseFacade, CancellationToken)"/> finds a difference.
        /// </summary>
        /// <exception cref="DataClassificationException">The message lists every difference.</exception>
        public static async Task EnsureNoDataClassificationDriftAsync(
            this DatabaseFacade database, CancellationToken cancellationToken = default) {
            var report = await database.GetDataClassificationDriftAsync(cancellationToken);

            if (report.HasDrift)
                throw new DataClassificationException(report.ToString());
        }
    }
}
