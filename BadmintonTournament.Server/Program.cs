using BadmintonTournament.Server.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.Configure<PersistenceOptions>(builder.Configuration.GetSection(PersistenceOptions.SectionName));
builder.Services.AddSingleton<MasterStateRepository>();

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
// Other environments (Testing): API endpoints only — no SPA hosting, no proxy.

app.Run();

public partial class Program { }
