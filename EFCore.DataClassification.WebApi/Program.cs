using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.WebApi.Middleware;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

// Lets "dotnet ef" write classification operations into migrations.
[assembly: DesignTimeServicesReference("EFCore.DataClassification.DesignTime.DataClassificationDesignTimeServices, EFCore.DataClassification")]

namespace EFCore.DataClassification.WebApi {
    public class Program {
        /// <summary>
        /// Protects the endpoints that describe where sensitive data is stored.
        /// </summary>
        public const string ClassificationMetadataPolicy = "ClassificationMetadata";

        public static void Main(string[] args) {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container.

            var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
            builder.Services.AddDbContext<AppDbContext>(options =>
            {
                options.UseSqlServer(connectionString)
                        .UseDataClassificationSqlServer();

            });
            
            // Replace this with your own authentication (for example JWT bearer tokens of your identity
            // provider). This sample issues no tokens, so outside Development every request is rejected.
            builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme)
                .AddBearerToken();

            builder.Services.AddAuthorization(options =>
                options.AddPolicy(ClassificationMetadataPolicy, policy => {
                    if (builder.Environment.IsDevelopment())
                        policy.RequireAssertion(_ => true);
                    else
                        // Narrow this down to the people who may see the metadata, e.g. with RequireRole.
                        policy.RequireAuthenticatedUser();
                }));

            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            builder.Services.AddProblemDetails();

            // Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen();

            var app = builder.Build();

            // Configure the HTTP request pipeline.

            // Exception handling middleware (must be first!)
            app.UseExceptionHandler();

            if (app.Environment.IsDevelopment()) {
                app.UseSwagger();
                app.UseSwaggerUI();
            }

            app.UseHttpsRedirection();

            app.UseAuthentication();
            app.UseAuthorization();


            // Classified columns as JSON and CSV, a summary and the drift between model and database.
            app.MapDataClassificationReports<AppDbContext>("/api/data-classifications", ClassificationMetadataPolicy);

            // Columns that look sensitive but are not classified. Needs the model only, no database.
            // A unit test can guard the same with context.Model.EnsureSensitiveColumnsClassified().
            app.MapGet("/api/data-classifications/unclassified",
                    (AppDbContext context) => context.Model.FindUnclassifiedSensitiveColumns())
                .RequireAuthorization(ClassificationMetadataPolicy);

            app.Run();
        }
    }
}
