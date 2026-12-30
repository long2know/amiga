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
string prefix = (app.Configuration["BASE_URL"] ?? "").Trim().Trim('/');
bool library = prefix.Length > 0 && !prefix.Equals("colonization", StringComparison.OrdinalIgnoreCase);
bool hasColonization = true;
var log = app.Logger;
Populous.Game.GameData? populous;
try
{
    settings.Validate();
    populous = AssetArchives.LoadPopulous(settings, app.Configuration["POPULOUS_ADF"], log);
    try
    {
        AssetArchives.Load(settings, log);
        app.Services.GetRequiredService<IGameFactory>().EnsureReady();
    }
    catch (InvalidOperationException ex) when (library || populous != null ||
        app.Environment.WebRootFileProvider.GetFileInfo("emulator/runtime/loader.js").Exists)
    {
        hasColonization = false;
        library = true;
        if (settings.AssetDirectory != null) settings.SaveDirectory ??= Path.Combine(settings.AssetDirectory, "saves");
        log.LogWarning("Colonization unavailable: {Reason}", ex.Message);
    }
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

if (prefix.Length > 0) app.UsePathBase("/" + prefix);
if (library)
{
    app.Use(async (context, next) =>
    {
        if (context.Request.Path == "/")
            context.Request.Path = "/library.html";
        else if (!hasColonization && context.Request.Path.StartsWithSegments("/colonization"))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync("Colonization requires colonization-amiga.zip in /app/data. Restart after adding it.");
            return;
        }
        await next();
    });
    app.UsePathBase("/colonization");
}
app.Use(async (context, next) =>
{
    var request = context.Request;
    if ((!request.Path.HasValue && request.PathBase.HasValue) || request.Path == "/populous" || request.Path == "/emulator")
    {
        // Keep an external reverse-proxy prefix even when it was stripped upstream.
        string last = (request.PathBase + request.Path).Value!.Split('/')[^1];
        context.Response.Redirect($"./{last}/{request.QueryString}");
    }
    else
        await next();
});
app.UseWebSockets();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // Only the client in wwwroot is served; revalidate so updates reach installed (PWA) clients.
    FileProvider = app.Environment.WebRootFileProvider,
    ContentTypeProvider = ClientContentTypes.Provider,
    OnPrepareResponse = c =>
    {
        var headers = c.Context.Response.Headers;
        headers.CacheControl = "no-cache";
        if (c.Context.Request.Path.StartsWithSegments("/emulator"))
        {
            // Only the browser emulator needs SharedArrayBuffer for hard drive and CD workers.
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Embedder-Policy"] = "require-corp";
        }
    },
});

app.UseRouting();
EmulatorLibrary.Map(app);
PopulousEndpoints.Map(app, settings, populous);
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
