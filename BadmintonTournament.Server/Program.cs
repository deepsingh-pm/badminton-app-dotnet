using System.Text.Json;
using BadmintonTournament.Server.Persistence;
using BadmintonTournament.Server.Realtime;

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

builder.Services.AddOpenApi();

builder.Services.Configure<PersistenceOptions>(builder.Configuration.GetSection(PersistenceOptions.SectionName));
builder.Services.AddSingleton<MasterStateRepository>();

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

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

app.MapStateApi();
app.MapHub<EventsHub>("/hubs/events");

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
