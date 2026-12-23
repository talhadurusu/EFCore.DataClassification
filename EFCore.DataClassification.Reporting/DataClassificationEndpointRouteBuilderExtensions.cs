using EFCore.DataClassification.Reporting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder {
    /// <summary>
    /// Endpoints that report the data classification of a database.
    /// </summary>
    public static class DataClassificationEndpointRouteBuilderExtensions {

        /// <summary>
        /// Maps these GET endpoints under <paramref name="pattern"/>:
        /// the root (classified columns as JSON), "csv" (the same as a CSV download), "summary" and "drift".
        /// </summary>
        /// <remarks>
        /// The endpoints require authorization, because they describe where sensitive data is stored.
        /// To open them anyway, call <c>AllowAnonymous()</c> on the returned group.
        /// </remarks>
        /// <typeparam name="TContext">The context whose database is reported, registered for dependency injection.</typeparam>
        /// <param name="endpoints">The application.</param>
        /// <param name="pattern">Route prefix.</param>
        /// <param name="authorizationPolicy">Name of the policy to require; the default policy when omitted.</param>
        public static RouteGroupBuilder MapDataClassificationReports<TContext>(
            this IEndpointRouteBuilder endpoints,
            string pattern = "/data-classifications",
            string? authorizationPolicy = null)
            where TContext : DbContext {
            var group = endpoints.MapGroup(pattern);

            if (authorizationPolicy is null)
                group.RequireAuthorization();
            else
                group.RequireAuthorization(authorizationPolicy);

            group.MapGet("", async (HttpContext http, CancellationToken cancellationToken) =>
                Results.Ok(await ClassificationsAsync<TContext>(http, cancellationToken)));

            group.MapGet("csv", async (HttpContext http, CancellationToken cancellationToken) =>
                Results.File(
                    ClassificationCsv.Write(await ClassificationsAsync<TContext>(http, cancellationToken)),
                    "text/csv; charset=utf-8",
                    $"data-classifications-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv"));

            group.MapGet("summary", async (HttpContext http, CancellationToken cancellationToken) =>
                Results.Ok(ClassificationSummary.Create(
                    await ClassificationsAsync<TContext>(http, cancellationToken))));

            group.MapGet("drift", async (HttpContext http, CancellationToken cancellationToken) =>
                Results.Ok(await Source(http).GetDriftAsync(Context<TContext>(http), cancellationToken)));

            return group;
        }

        private static Task<IReadOnlyList<EFCore.DataClassification.Models.DatabaseColumnClassification>>
            ClassificationsAsync<TContext>(HttpContext http, CancellationToken cancellationToken)
            where TContext : DbContext
            => Source(http).GetClassificationsAsync(Context<TContext>(http), cancellationToken);

        private static TContext Context<TContext>(HttpContext http) where TContext : DbContext
            => http.RequestServices.GetRequiredService<TContext>();

        private static IReportSource Source(HttpContext http)
            => http.RequestServices.GetService<IReportSource>() ?? DatabaseReportSource.Instance;
    }
}
