using Colonization.Web.Sessions;
using Microsoft.AspNetCore.StaticFiles;

namespace Colonization.Web;

internal static class DebugInfo
{
    public static object Describe(GameSession s) => new
    {
        id = s.Id,
        connected = s.IsConnected,
        ticks = s.Ticks,
        frameVersion = s.FrameVersion,
        frameHash = s.FrameHash().ToString("x8"),
        textInput = s.TextInput != null,
        persistentSaves = s.SaveDirectory != null,
        contextActions = s.ContextActions.Select(a => a.Label),
        choices = s.Choices?.Items.Select(c => c.Label),
        hasKeyboard = s.HasKeyboard,
        framesSent = s.Connection?.FramesSent,
        framesDeferred = s.Connection?.FramesDeferred,
        audioPacketsSent = s.Connection?.AudioPacketsSent,
        audioPacketsDropped = s.Connection?.AudioPacketsDropped,
        bytesSent = s.Connection?.BytesSent,
        drawLists = s.PublishesDrawLists,
        drawListsSent = s.Connection?.DrawListsSent,
        drawListBytes = s.Connection?.DrawListBytes,
        packCoverage = Coverage(s),
        recentInput = s.RecentInput,
    };

    /// <summary>Pack hits/misses of the latest draw list (Enhanced mode only), by key (docs/ENHANCED.md B).</summary>
    private static object? Coverage(GameSession s)
    {
        var list = s.LatestDrawList().List;
        if (list == null) return null;
        var c = new Colonization.Game.Engine.Rendering.PackCoverage().Add(list, HdPackEndpoints.Pack);
        return new
        {
            hits = c.Hits,
            misses = c.Misses,
            raw = c.Raw,
            rawPixels = c.RawPixels,
            missed = c.Entries.Where(e => e.Kind == Colonization.Game.Engine.Rendering.CoverageKind.Miss)
                .ToDictionary(e => e.Key, e => e.Reason),
            rawImages = c.Entries.Where(e => e.Kind == Colonization.Game.Engine.Rendering.CoverageKind.Raw)
                .ToDictionary(e => e.Key, e => e.Count),
            generated = c.Entries.Where(e => e.Kind == Colonization.Game.Engine.Rendering.CoverageKind.Generated)
                .ToDictionary(e => e.Key, e => e.Count),
        };
    }
}

internal static class ClientContentTypes
{
    public static readonly FileExtensionContentTypeProvider Provider = Create();

    private static FileExtensionContentTypeProvider Create()
    {
        var p = new FileExtensionContentTypeProvider();
        p.Mappings[".webmanifest"] = "application/manifest+json";
        p.Mappings[".mjs"] = "text/javascript";
        p.Mappings[".data"] = "application/octet-stream";
        p.Mappings[".glsl"] = "text/plain; charset=utf-8"; // filter shaders (js/filters/shaders)
        return p;
    }
}
