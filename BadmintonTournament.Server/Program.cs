using System.Text.Json;
using BadmintonTournament.Server.Persistence;
using BadmintonTournament.Server.Realtime;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

// Production env detection has to happen BEFORE WebApplication.CreateBuilder
// because ContentRootPath / WebRootPath are baked into the host at build
// time. Setting builder.Environment.ContentRootPath after CreateBuilder is
// effectively a no-op: the runtime IHostEnvironment.ContentRootPath stays
// at the original cwd-based value, and WebRootFileProvider stays bound to
// <cwd>/wwwroot. That made GET / return 404 whenever the .exe was launched
// from any cwd that didn't have a sibling wwwroot/ — start.bat masked it
// (start.bat cds into the install dir first), so the bug only surfaced for
// users who launched the .exe via a shortcut with no "Start in" set.
var aspEnv = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
          ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
var isProductionLaunch = string.IsNullOrEmpty(aspEnv)
                      || string.Equals(aspEnv, "Production", StringComparison.OrdinalIgnoreCase);

// WebApplicationOptions.ContentRootPath is init-only, so the prod branch
// builds its options inline. WebRootPath defaults to <ContentRootPath>/
// wwwroot when null, which is exactly what we want — leave it unset.
var builder = isProductionLaunch
    ? WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory,
        })
    : WebApplication.CreateBuilder(args);

if (builder.Environment.IsProduction())
{
    // Layer config.json next to the .exe over the embedded appsettings,
    // and translate top-level "port" / "host" into the listening URL.
    // ContentRootPath is now exeDir (set above), so the relative
    // "./scoring-output" in config.json resolves next to the .exe too.
    var exeDir = builder.Environment.ContentRootPath;
    builder.Configuration.AddJsonFile(Path.Combine(exeDir, "config.json"), optional: true, reloadOnChange: false);

    var port = builder.Configuration.GetValue<int?>("port") ?? 3000;
    var host = builder.Configuration.GetValue<string>("host") ?? "127.0.0.1";
    builder.WebHost.UseUrls($"http://{host}:{port}");
}

builder.Services.Configure<PersistenceOptions>(builder.Configuration.GetSection(PersistenceOptions.SectionName));
builder.Services.AddSingleton<MasterStateRepository>();

// ---------- Swagger / OpenAPI ----------
// Enabled by default in every environment so the graphics team and
// operators can browse the live API without external tooling. The
// "Swagger:Enabled" config key (appsettings.json + config.json overlay)
// gates BOTH service registration and middleware — flipping it off
// removes /swagger and /swagger/v1/swagger.json from the route table
// entirely.
var swaggerEnabled = builder.Configuration.GetValue<bool?>("Swagger:Enabled") ?? true;
if (swaggerEnabled)
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        // Resolve VERSION across all the places it can land:
        //   * ContentRootPath/VERSION  — set by dotnet publish (the file
        //     is linked into the output via the .csproj Content item).
        //   * AppContext.BaseDirectory/VERSION — bin/Debug/net10.0/.
        //     This is where `dotnet run` from the project folder looks
        //     after the build copies it in.
        //   * ContentRootPath/../VERSION — repo-root location used by
        //     `dotnet run` when ContentRootPath is the project source
        //     directory (Development).
        // Falls back to "dev" if none exist (e.g. the file was never
        // copied for whatever reason).
        var candidates = new[]
        {
            Path.Combine(builder.Environment.ContentRootPath, "VERSION"),
            Path.Combine(AppContext.BaseDirectory, "VERSION"),
            Path.Combine(builder.Environment.ContentRootPath, "..", "VERSION"),
        };
        var versionPath = candidates.FirstOrDefault(File.Exists);
        var version = versionPath is not null
            ? File.ReadAllText(versionPath).Trim().TrimStart('v', 'V')
            : "dev";

        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "Badminton Tournament API",
            Version = version,
            Description =
                "REST API for the Badminton Tournament scoring app. The /api/* surface " +
                "powers the React operator UI (live scoring, tournament setup, roster) " +
                "and is mirrored 1:1 from the v1 Node implementation. Endpoints under " +
                "/api/wasp/ produce pre-baked Wasp3D scene payloads — flat-ish JSON " +
                "objects whose fields are bound directly to graphics-overlay scenes " +
                "(live scoreboards, brackets, group standings, player stat cards). " +
                "Realtime updates are delivered separately over the SignalR hub at " +
                "/hubs/events.",
        });
    });
}

// ---------- Persistence + SignalR ----------

builder.Services.AddSignalR().AddJsonProtocol(options =>
{
    // Match Express's res.json camelCase output — Live, Rules, etc. all use
    // PascalCase property names in C# but ship as camelCase on the wire.
    options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddReverseProxy();
}

var app = builder.Build();

if (swaggerEnabled)
{
    // Keep Swagger ahead of static files / SPA fallback so /swagger and
    // /swagger/v1/swagger.json win against MapFallbackToFile in
    // production. Default routes:
    //   GET /swagger/v1/swagger.json   — OpenAPI 3.0 document
    //   GET /swagger                   — Swagger UI (browseable docs)
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Badminton Tournament API");
        options.DocumentTitle = "Badminton Tournament API — Swagger";
    });
}

app.MapGet("/api/health", () => Results.Ok(new HealthResponse { Status = "ok" }))
   .WithName("GetHealth")
   .WithTags("Health")
   .WithSummary("Liveness probe.")
   .WithDescription("Returns { status: \"ok\" } while the process is accepting connections. Cheap — does not touch the database.")
   .Produces<HealthResponse>(StatusCodes.Status200OK);

app.MapStateApi();
app.MapAssetEndpoints();
app.MapHub<EventsHub>("/hubs/events");

// One-shot migration of legacy inline base64 photos into shared-drive
// files. Triggers the repo's lazy init (EnsureCreatedAsync, legacy v1
// JSON import, hydrate) and then walks every player with a data-URL
// Photo, writes the bytes to disk, and clears the field. No-op on
// fresh deploys; rerunnable cheaply on every startup. Skipped in
// Testing so unit tests retain control over their fixtures.
if (!app.Environment.IsEnvironment("Testing"))
{
    var repo = app.Services.GetRequiredService<MasterStateRepository>();
    var persistenceOptions = app.Services.GetRequiredService<IOptions<PersistenceOptions>>().Value;
    await PhotoMigrator.MigrateAsync(repo, persistenceOptions, app.Environment.ContentRootPath);
}

if (app.Environment.IsDevelopment())
{
    var spaTarget = app.Configuration["SpaProxy:Url"] ?? "http://localhost:5173";
    app.UseWebSockets();
    app.MapForwarder("/{**catch-all}", spaTarget);
}
else if (app.Environment.IsProduction())
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallbackToFile("index.html");
}
// Other environments (Testing): API + Hub endpoints only.

app.Run();

public partial class Program { }
