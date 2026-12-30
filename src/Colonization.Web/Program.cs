using Colonization.Web;
using Colonization.Web.Sessions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<WebHostSettings>(builder.Configuration.GetSection(WebHostSettings.Section));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<WebHostSettings>>().Value);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IGameFactory, OriginalDataGameFactory>();
builder.Services.AddSingleton<SaveStore>();
builder.Services.AddSingleton<SessionManager>();
builder.Services.AddHostedService<SessionSweeper>();

var app = builder.Build();
var settings = app.Services.GetRequiredService<WebHostSettings>();
var log = app.Logger;
try
{
    settings.Validate();
    AssetArchives.Load(settings);
    app.Services.GetRequiredService<IGameFactory>().EnsureReady();
}
catch (InvalidOperationException ex)
{
    log.LogCritical("{Message}", ex.Message);
    return 1;
}
if (app.Services.GetRequiredService<IGameFactory>() is OriginalDataGameFactory { DataPath: { } dataPath } &&
    app.Environment.WebRootPath is { } webRoot &&
    Path.GetFullPath(dataPath).StartsWith(Path.GetFullPath(webRoot), StringComparison.OrdinalIgnoreCase))
{
    log.LogCritical("The game data must not be inside the web root ({WebRoot}).", webRoot);
    return 1;
}

// Clients reconnect to a fresh session when the server is back (their saves persist).
app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<SessionManager>().Shutdown());

string prefix = (app.Configuration["BASE_URL"] ?? "").Trim().Trim('/');
if (prefix.Length > 0)
{
    app.UsePathBase("/" + prefix);
    app.Use(async (context, next) =>
    {
        if (!context.Request.Path.HasValue && context.Request.PathBase.HasValue)
            context.Response.Redirect(context.Request.PathBase + "/" + context.Request.QueryString);
        else
            await next();
    });
}
app.UseWebSockets();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // Only the client in wwwroot is served; revalidate so updates reach installed (PWA) clients.
    FileProvider = app.Environment.WebRootFileProvider,
    ContentTypeProvider = ClientContentTypes.Provider,
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
});

app.UseRouting();
app.Map("/ws", (HttpContext ctx, SessionManager sessions, WebHostSettings s, ILogger<SessionManager> l) =>
    GameSocketEndpoint.HandleAsync(ctx, sessions, s, l));
SaveEndpoints.Map(app);
HdPackEndpoints.Map(app, HdPackEndpoints.Locate(settings,
    (app.Services.GetRequiredService<IGameFactory>() as OriginalDataGameFactory)?.DataPath), log);
app.MapGet("/healthz", (SessionManager sessions) => Results.Ok(new
{
    status = "ok",
    sessions = sessions.Sessions.Count,
    connected = sessions.Sessions.Count(s => s.IsConnected),
    max = settings.MaxSessions,
}));
if (settings.EnableDebugEndpoints)
{
    log.LogWarning("Debug endpoints enabled (/debug/sessions) — do not expose this server publicly.");
    app.MapGet("/debug/sessions", (SessionManager sessions) => sessions.Sessions.Select(DebugInfo.Describe));
    // Simulates a server restart for the clients (what ApplicationStopping does) without stopping the process.
    app.MapPost("/debug/restart-sessions", (SessionManager sessions) =>
    {
        sessions.Shutdown();
        return Results.NoContent();
    });
}

app.Run();
return 0;

public partial class Program;
