using System.Text.Json;
using BadmintonTournament.Server.Persistence;
using BadmintonTournament.Server.Realtime;

var builder = WebApplication.CreateBuilder(args);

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
