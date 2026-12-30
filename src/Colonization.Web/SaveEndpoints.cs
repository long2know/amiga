using Colonization.Web.Sessions;

namespace Colonization.Web;

/// <summary>
/// The browser's save folder over HTTP (backup / restore / move a game to another device). The client id travels
/// in the <c>X-Colonization-Client</c> header — never a cookie, so other sites cannot use it (no CSRF).
/// <list type="bullet">
/// <item><c>GET /api/saves</c> → <c>[{name, size, modified}]</c></item>
/// <item><c>GET /api/saves/{name}</c> → the file; <c>PUT</c> stores the request body; <c>DELETE</c> removes it</item>
/// </list>
/// Names: <c>ColonyNN.sav</c> (slots 00–07 manual, 08–10 autosaves) and <c>HallFame.dat</c>, case-insensitive.
/// </summary>
public static class SaveEndpoints
{
    public const string ClientHeader = "X-Colonization-Client";

    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/saves");
        group.MapGet("/", (HttpContext ctx, SaveStore store) =>
            Client(ctx) is { } id ? Results.Ok(store.List(id)) : Results.BadRequest());
        group.MapGet("/{name}", (string name, HttpContext ctx, SaveStore store) =>
        {
            if (Client(ctx) is not { } id || SaveStore.CanonicalFileName(name) is not { } file) return Results.BadRequest();
            return store.Read(id, file) is { } data ? Results.File(data, "application/octet-stream", file) : Results.NotFound();
        });
        group.MapPut("/{name}", async (string name, HttpContext ctx, SaveStore store) =>
        {
            if (Client(ctx) is not { } id || SaveStore.CanonicalFileName(name) is null) return Results.BadRequest();
            if (ctx.Request.ContentLength > store.MaxFileBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            using var body = new MemoryStream();
            var buffer = new byte[16384];
            int n;
            while ((n = await ctx.Request.Body.ReadAsync(buffer, ctx.RequestAborted)) > 0)
            {
                if (body.Length + n > store.MaxFileBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                body.Write(buffer, 0, n);
            }
            if (body.Length == 0) return Results.BadRequest();
            string file = store.Write(id, name, body.GetBuffer().AsSpan(0, (int)body.Length));
            return Results.Ok(new { name = file, size = body.Length });
        });
        group.MapDelete("/{name}", (string name, HttpContext ctx, SaveStore store) =>
        {
            if (Client(ctx) is not { } id || SaveStore.CanonicalFileName(name) is null) return Results.BadRequest();
            return store.Delete(id, name) ? Results.NoContent() : Results.NotFound();
        });
    }

    private static string? Client(HttpContext ctx)
    {
        string id = ctx.Request.Headers[ClientHeader].ToString();
        return SaveStore.IsValidClientId(id) ? id : null;
    }
}
