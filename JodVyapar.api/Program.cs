using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Email;
using JodVyapar.Api.Common.Errors;
using JodVyapar.Api.Common.RateLimiting;
using JodVyapar.Api.Common.Storage;
using JodVyapar.Api.Common.Validation;
using JodVyapar.Api.Common.Web;
using JodVyapar.Api.Features.Admin;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using JodVyapar.Api.Features.Profiles;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using JodVyapar.Api.Infrastructure.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Serilog;

// If the app can't start, write why to logs\startup-error-<time>.txt (IIS shows only "500").
StartupFailureLog.Register();

var builder = WebApplication.CreateBuilder(args);

// Outside Development: refuse to start without the settings production needs (lists every problem).
ProductionConfigurationCheck.Enforce(builder.Configuration, builder.Environment);

// Logging: levels and console from the "Serilog" section; daily files in Logs:Folder (keep it outside the published
// folder on a server, e.g. D:\JodVyapar\logs). Every line carries the request id.
const string LogTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] ({RequestId}) {SourceContext}: {Message:lj}{NewLine}{Exception}";
builder.Host.UseSerilog((context, logger) => logger
    .ReadFrom.Configuration(context.Configuration)
    .WriteTo.Console(outputTemplate: LogTemplate)
    .WriteTo.File(
        Path.Combine(Path.GetFullPath(context.Configuration["Logs:Folder"] is { Length: > 0 } folder ? folder : "logs", context.HostingEnvironment.ContentRootPath), "jodvyapar-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: context.Configuration.GetValue("Logs:RetainedFileCount", 30),
        outputTemplate: LogTemplate));

// Database. The schema comes from the SQL scripts in /Database (EF Core never creates tables).
// The connection string is resolved lazily so tests can override it.
builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseSqlServer(services.GetRequiredService<IConfiguration>().GetRequiredValue("ConnectionStrings:Default")));

// Errors are always returned as ProblemDetails (with the requestId users can quote); forwarded headers only from
// the proxies in ReverseProxy.
builder.Services.AddWebHardening(builder.Configuration);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Controllers + FluentValidation (validators are discovered from this assembly).
builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddControllers(options =>
{
    // FluentValidation owns "required" rules; avoid duplicate implicit errors for non-nullable strings.
    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    options.Filters.Add<FluentValidationFilter>();

    // Deny by default: an action without [Authorize] or [AllowAnonymous] needs a signed-in user, so a new controller
    // can't become public by accident. (A filter, not a fallback policy, so unknown URLs stay 404 instead of 401.)
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.Authorization.AuthorizeFilter());
});

// Email outbox (SMTP, or the log in Development) and per-IP rate limits for auth endpoints.
builder.Services.AddEmail(builder.Configuration, builder.Environment);
builder.Services.AddAppRateLimiting();

// Feature services.
builder.Services.AddIdentityFeature(builder.Configuration);
builder.Services.AddScoped<ReferenceService>();
builder.Services.AddScoped<ProfileService>();
builder.Services.AddScoped<VerificationDocumentService>();
builder.Services.AddScoped<IActivityLogger, ActivityLogger>();
builder.Services.AddScoped<ListingReferenceChecker>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddMatchingFeature(builder.Configuration);
builder.Services.AddDealsFeature(builder.Configuration);
builder.Services.AddAdminFeature();

// Uploaded files. To move to Azure Blob, register a different IFileStorage here (see IFileStorage).
builder.Services.Configure<FileStorageOptions>(builder.Configuration.GetSection(FileStorageOptions.SectionName));
builder.Services.AddSingleton<IFileStorage, LocalDiskFileStorage>();

// Private files (verification documents), in their own folder and never on a public route (see IPrivateFileStorage).
builder.Services.Configure<PrivateFileStorageOptions>(builder.Configuration.GetSection(PrivateFileStorageOptions.SectionName));
builder.Services.AddSingleton<IPrivateFileStorage, LocalDiskPrivateFileStorage>();

// CORS for the Angular dev server (origins configurable via Cors:AllowedOrigins).
const string CorsPolicy = "Frontend";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy(CorsPolicy, policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

// Swagger with a JWT bearer "Authorize" button.
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "JodVyapar API", Version = "v1" });

    var bearerScheme = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the access token returned by /api/v1/auth/login (without the 'Bearer ' prefix).",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
    };
    options.AddSecurityDefinition("Bearer", bearerScheme);
    options.AddSecurityRequirement(new OpenApiSecurityRequirement { [bearerScheme] = [] });
});

// QuestPDF (deal summary PDFs). Community licence: free for businesses under USD 1M annual gross revenue
// (https://www.questpdf.com/license/); switch to LicenseType.Professional before the company passes that.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var app = builder.Build();

// Client IP and scheme from a trusted proxy first, so everything after (logs, rate limits, HTTPS) sees the real ones.
app.UseForwardedHeaders();
app.UseFullRequestPath();
app.UseRouting();
app.UseRequestIdAndSecurityHeaders();

// Request logging goes next so it records the status the client actually got (after the exception handler).
// It logs the path without the query string.
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors(CorsPolicy);
app.UseAuthentication();

// After authentication: the public catalogue limits visitors by IP but not signed-in users.
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();

// Say at startup, not on the first upload, when there is nowhere to store images.
if (LocalDiskFileStorage.ResolveRoot(app.Services.GetRequiredService<IOptions<FileStorageOptions>>().Value, app.Environment.ContentRootPath) is null)
{
    app.Logger.LogWarning("Image uploads will fail: {Message}", LocalDiskFileStorage.MissingRootMessage);
}

if (LocalDiskPrivateFileStorage.ResolveRoot(app.Services.GetRequiredService<IOptions<PrivateFileStorageOptions>>().Value, app.Environment.ContentRootPath) is null)
{
    app.Logger.LogWarning("Verification document uploads will fail: {Message}", LocalDiskPrivateFileStorage.MissingRootMessage);
}

// Storage inside the published folder (shared hosting) is allowed, but an update must keep it.
foreach (var (setting, root) in new[]
{
    ("FileStorage:RootPath", LocalDiskFileStorage.ResolveRoot(app.Services.GetRequiredService<IOptions<FileStorageOptions>>().Value, app.Environment.ContentRootPath)),
    ("PrivateFileStorage:RootPath", LocalDiskPrivateFileStorage.ResolveRoot(app.Services.GetRequiredService<IOptions<PrivateFileStorageOptions>>().Value, app.Environment.ContentRootPath)),
})
{
    if (root is not null && ProductionConfigurationCheck.IsInsideFolder(root, app.Environment.ContentRootPath))
    {
        app.Logger.LogWarning("{Setting} is inside the API folder: when updating, never delete or replace App_Data, or uploaded files are lost", setting);
    }
}

// Creates the admin user only; it never creates tables.
try
{
    await AdminSeeder.SeedAsync(app.Services);
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Admin seeding failed. Has the database been created with Database/01_CreateTables.sql and 02_SeedData.sql?");
}

await app.RunAsync();

// Exposed for WebApplicationFactory in the integration tests.
public partial class Program { }
