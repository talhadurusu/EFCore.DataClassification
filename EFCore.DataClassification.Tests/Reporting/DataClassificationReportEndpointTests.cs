using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Models;
using EFCore.DataClassification.Reporting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EFCore.DataClassification.Tests.Reporting;

/// <summary>
/// The reporting endpoints in a TestServer, with a data source in place of SQL Server.
/// </summary>
public class DataClassificationReportEndpointTests {
    private static readonly string[] Routes = {
        "/reports", "/reports/csv", "/reports/summary", "/reports/drift"
    };

    [Fact]
    public async Task WithoutAUser_EveryEndpointIs401_AndNothingIsRead() {
        var source = new FakeSource();
        await using var app = await StartAsync(source);
        using var client = app.GetTestClient();

        foreach (var route in Routes)
            Assert.Equal((route, HttpStatusCode.Unauthorized), (route, (await client.GetAsync(route)).StatusCode));

        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task DefaultPolicy_AllowsAnAuthenticatedUser() {
        await using var app = await StartAsync(new FakeSource());
        using var client = Client(app, "anyone");

        foreach (var route in Routes)
            Assert.Equal((route, HttpStatusCode.OK), (route, (await client.GetAsync(route)).StatusCode));
    }

    [Theory]
    [InlineData("auditor", HttpStatusCode.OK)]
    [InlineData("intern", HttpStatusCode.Forbidden)]
    public async Task NamedPolicy_Decides(string role, HttpStatusCode expected) {
        await using var app = await StartAsync(new FakeSource(), policy: "Audit");
        using var client = Client(app, role);

        foreach (var route in Routes)
            Assert.Equal((route, expected), (route, (await client.GetAsync(route)).StatusCode));
    }

    [Fact]
    public async Task AllowAnonymous_ByTheCaller_OpensTheEndpoints() {
        await using var app = await StartAsync(new FakeSource(), configure: group => group.AllowAnonymous());
        using var client = app.GetTestClient();

        foreach (var route in Routes)
            Assert.Equal((route, HttpStatusCode.OK), (route, (await client.GetAsync(route)).StatusCode));
    }

    [Fact]
    public async Task Json_ListsBothKindsOfMetadata() {
        await using var app = await StartAsync(new FakeSource {
            Classifications = {
                new("dbo", "Users", "Email", new("PII", "Email", "HIGH"), new("PII", "Email", "High"))
            }
        });
        using var client = Client(app, "anyone");

        using var json = JsonDocument.Parse(await client.GetStringAsync("/reports"));

        var row = Assert.Single(json.RootElement.EnumerateArray().ToList());
        Assert.Equal("Users", row.GetProperty("table").GetString());
        Assert.Equal("HIGH", row.GetProperty("rank").GetString());
        Assert.Equal("High", row.GetProperty("extendedProperties").GetProperty("rank").GetString());
    }

    [Fact]
    public async Task Csv_HasABom_QuotesAsRfc4180_AndDefusesFormulas() {
        await using var app = await StartAsync(new FakeSource {
            Classifications = {
                new("dbo", "a,b", "say \"hi\"", new("=1+1", "+cmd", "HIGH"), null),
                new("dbo", "-t", "@c", new("\tx", "\rz", null), null),
                new("dbo", "two\nlines", "Şifre", null, new("=HYPERLINK(\"u\",\"v\")", "a-b=c", null))
            }
        });
        using var client = Client(app, "anyone");

        var response = await client.GetAsync("/reports/csv");
        var bytes = await response.Content.ReadAsByteArrayAsync();

        var expected = "Schema,Table,Column,Label,InformationType,Rank\r\n" +
                       "dbo,\"a,b\",\"say \"\"hi\"\"\",'=1+1,'+cmd,HIGH\r\n" +
                       "dbo,'-t,'@c,'\tx,\"'\rz\",\r\n" +
                       "dbo,\"two\nlines\",Şifre,\"'=HYPERLINK(\"\"u\"\",\"\"v\"\")\",a-b=c,\r\n";
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(expected)).ToArray(), bytes);
        Assert.Equal("text/csv; charset=utf-8", response.Content.Headers.ContentType!.ToString());
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.EndsWith(".csv", response.Content.Headers.ContentDisposition.FileName!.Trim('"'));
    }

    [Fact]
    public async Task Summary_CountsPerRankAndInformationType() {
        await using var app = await StartAsync(new FakeSource {
            Classifications = {
                new("dbo", "t", "a", new("l", "Email", "HIGH"), null),
                new("dbo", "t", "b", null, new("l", "Email", "High")),
                new("dbo", "t", "c", new("l", null, null), null)
            }
        });
        using var client = Client(app, "anyone");

        using var json = JsonDocument.Parse(await client.GetStringAsync("/reports/summary"));

        Assert.Equal(3, json.RootElement.GetProperty("totalClassifiedColumns").GetInt32());
        Assert.Equal(new[] { "HIGH=2", "Unknown=1" }, Counts(json, "byRank"));
        Assert.Equal(new[] { "Email=2", "Unknown=1" }, Counts(json, "byInformationType"));
    }

    [Fact]
    public async Task Drift_ReturnsTheReportWithNamedKinds() {
        await using var app = await StartAsync(new FakeSource {
            Drift = new DataClassificationDriftReport(
                new[] {
                    new DataClassificationDriftItem(
                        DataClassificationDriftKind.Changed, DataClassificationSource.ExtendedProperties,
                        "dbo", "Users", "Email", new("PII", "Email", "High"), new("PII", "Email", "Low"))
                },
                NativeClassificationSupported: false)
        });
        using var client = Client(app, "anyone");

        using var json = JsonDocument.Parse(await client.GetStringAsync("/reports/drift"));

        Assert.True(json.RootElement.GetProperty("hasDrift").GetBoolean());
        Assert.False(json.RootElement.GetProperty("nativeClassificationSupported").GetBoolean());
        var item = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToList());
        Assert.Equal("Changed", item.GetProperty("kind").GetString());
        Assert.Equal("ExtendedProperties", item.GetProperty("source").GetString());
        Assert.Equal("Low", item.GetProperty("actual").GetProperty("rank").GetString());
        Assert.Equal("Rank", Assert.Single(item.GetProperty("changedFields").EnumerateArray().ToList()).GetString());
    }

    [Fact]
    public async Task WithoutAReplacement_TheDatabaseIsTheSource() {
        // The registered context uses the InMemory provider, which the real source rejects.
        await using var app = await StartAsync(source: null);
        using var client = Client(app, "anyone");

        foreach (var route in Routes) {
            var exception = await Assert.ThrowsAsync<DataClassificationException>(() => client.GetAsync(route));
            Assert.Contains("only be read from SQL Server", exception.Message);
        }
    }

    private static string[] Counts(JsonDocument json, string name)
        => json.RootElement.GetProperty(name).EnumerateArray()
            .Select(e => $"{e.GetProperty("name").GetString()}={e.GetProperty("count").GetInt32()}")
            .ToArray();

    private static HttpClient Client(WebApplication app, string role) {
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(HeaderAuthentication.Header, role);
        return client;
    }

    private static async Task<WebApplication> StartAsync(
        IReportSource? source, string? policy = null, Action<IEndpointConventionBuilder>? configure = null) {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddDbContext<ReportContext>(o => o.UseInMemoryDatabase("reports"));
        builder.Services.AddAuthentication(HeaderAuthentication.Scheme)
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>(HeaderAuthentication.Scheme, null);
        builder.Services.AddAuthorization(o => o.AddPolicy("Audit", p => p.RequireRole("auditor")));
        if (source is not null)
            builder.Services.AddSingleton(source);

        var app = builder.Build();
        var group = app.MapDataClassificationReports<ReportContext>("/reports", policy);
        configure?.Invoke(group);
        await app.StartAsync();
        return app;
    }

    private sealed class ReportContext(DbContextOptions<ReportContext> options) : DbContext(options);

    private sealed class FakeSource : IReportSource {
        public List<DatabaseColumnClassification> Classifications { get; } = new();
        public DataClassificationDriftReport Drift { get; init; } =
            new(new List<DataClassificationDriftItem>(), true);
        public int Reads { get; private set; }

        public Task<IReadOnlyList<DatabaseColumnClassification>> GetClassificationsAsync(
            DbContext context, CancellationToken cancellationToken) {
            Reads++;
            return Task.FromResult<IReadOnlyList<DatabaseColumnClassification>>(Classifications);
        }

        public Task<DataClassificationDriftReport> GetDriftAsync(
            DbContext context, CancellationToken cancellationToken) {
            Reads++;
            return Task.FromResult(Drift);
        }
    }

    /// <summary>
    /// Signs in a user with the role named in a request header.
    /// </summary>
    private sealed class HeaderAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder) {
        public new const string Scheme = "Header";
        public const string Header = "X-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() {
            if (!Request.Headers.TryGetValue(Header, out var role))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role.ToString()) }, Scheme);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
        }
    }
}
