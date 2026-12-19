using MtgDeckEngine.Ai;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Graph;
using MtgDeckEngine.Graph.Repositories;
using MtgDeckEngine.Graph.Validation;
using MtgDeckEngine.Ingestion;

var builder = WebApplication.CreateBuilder(args);

// Optional gitignored local overrides for secrets — used only when
// `dotnet user-secrets` isn't a convenient fit.
builder.Configuration.AddJsonFile("appsettings.Local.json",
    optional: true, reloadOnChange: true);

builder.Services.AddControllers()
    // Serialise enums by name. CommanderMeta.Source is meaningless to a client
    // as the integer 2, and a renumbering would silently change the contract.
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(
        new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddOpenApi();

// CORS — open in Development for the Angular dev server (ng serve, :4200).
// In Production the frontend is served from the same origin, so no CORS is needed.
const string DevCorsPolicy = "dev-frontend";
builder.Services.AddCors(o => o.AddPolicy(DevCorsPolicy, p =>
    p.WithOrigins("http://localhost:4200", "http://127.0.0.1:4200")
     .AllowAnyHeader()
     .AllowAnyMethod()));

builder.Services.Configure<FusekiOptions>(builder.Configuration.GetSection(FusekiOptions.SectionName));

builder.Services.AddHttpClient<FusekiGraphRepository>(c =>
{
    c.DefaultRequestHeaders.Add("Accept", "application/sparql-results+json");
});
builder.Services.AddSingleton<ShaclValidator>();

// Every write goes through SHACL on the way to the store. Decorating the
// repository is what makes that unconditional — see ValidatingGraphRepository.
builder.Services.AddSingleton<IGraphRepository>(sp =>
    new ValidatingGraphRepository(
        sp.GetRequiredService<FusekiGraphRepository>(),
        sp.GetRequiredService<ShaclValidator>(),
        sp.GetRequiredService<ILogger<ValidatingGraphRepository>>()));
builder.Services.AddSingleton<IDeckRecommendationService, DeckRecommendationService>();
builder.Services.AddSingleton<IFormatService, FormatService>();
builder.Services.AddSingleton<IDeckVerdictStore, DeckVerdictStore>();
builder.Services.AddSingleton<ISavedDeckService, SavedDeckService>();
builder.Services.AddSingleton<ICommanderDiscoveryService, CommanderDiscoveryService>();

builder.Services.AddMtgIngestion(builder.Configuration);
builder.Services.AddMtgAi(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (app.Environment.IsDevelopment())
    app.UseCors(DevCorsPolicy);

// The dev "http" launch profile binds no HTTPS port, so the middleware logs
// "Failed to determine the https port for redirect" on every start. In
// containers TLS terminates at the ingress anyway, so redirection only makes
// sense when this process actually serves HTTPS itself.
if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();
app.MapControllers();

app.MapGet("/", () => Results.Ok(new
{
    message = "Hello from GREEN v2",
    service = "MTG Deck Engine API",
    docs = "/openapi/v1.json"
}));

// Liveness: in-process only, never touches the DB. Keep this fast so a
// transient SPARQL outage doesn't cascade into pod restarts.
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Readiness: actually probes the triplestore with a cheap SPARQL ASK.
// k8s removes the pod from the LB when this fails, but does not restart it.
app.MapGet("/health/ready", async (IGraphRepository repo, CancellationToken ct) =>
{
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(3));
        await repo.QueryAsync("ASK WHERE { ?s ?p ?o }", cts.Token);
        return Results.Ok(new { status = "ready" });
    }
    catch (Exception ex)
    {
        return Results.Json(new { status = "not_ready", error = ex.Message },
            statusCode: 503);
    }
});

app.Run();

public partial class Program;
