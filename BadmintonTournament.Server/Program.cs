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

app.MapGet("/api/state", async (MasterStateRepository repo, CancellationToken ct) =>
{
    var state = await repo.ReadAsync(ct);
    return Results.Json(state, repo.JsonOptions);
});

if (app.Environment.IsDevelopment())
{
    var spaTarget = app.Configuration["SpaProxy:Url"] ?? "http://localhost:5173";
    app.UseWebSockets();
    app.MapForwarder("/{**catch-all}", spaTarget);
}
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallbackToFile("index.html");
}

app.Run();
