using System.Text.Json;
using BadmintonTournament.Server.Persistence;
using BadmintonTournament.Server.Realtime;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsProduction())
{
    // Anchor every relative path (config.json, ./scoring-output, etc.) to
    // the directory that contains the .exe — not whatever cwd the user
    // launched from. start.bat already cds into %~dp0, this is belt-and-
    // braces for users who launch the .exe directly from a shortcut.
    var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    builder.Environment.ContentRootPath = exeDir;
    builder.Configuration.AddJsonFile(Path.Combine(exeDir, "config.json"), optional: true, reloadOnChange: false);

    // Top-level port/host in config.json win over Urls/launchSettings — this
    // is the single knob the client README documents (port 3000 by default,
    // host 127.0.0.1 → switch to 0.0.0.0 for LAN access).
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
