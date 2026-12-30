namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Checks that recorded draw lists are exact: replaying the list at 1× with the original assets must reproduce the
/// rendered surface pixel for pixel without any repair patch. Enabled for every <see cref="SceneStack.Render"/> by the
/// environment variable <c>COLONIZATION_VERIFY_DRAWLIST=1</c> (run the whole test suite with it) or by tests directly.
/// </summary>
public static class DrawListVerifier
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("COLONIZATION_VERIFY_DRAWLIST") == "1";

    private static int s_checks;

    /// <summary>Number of lists verified so far (process-wide).</summary>
    public static int Checks => s_checks;

    /// <summary>Renders with recording (the surface's current pixels are the base) and verifies the list.</summary>
    public static void Verify(Surface surface, Action<Surface> render)
    {
        surface.EnableRecording();
        try
        {
            using (Surface.BeginRecordingScope()) render(surface);
            var list = surface.CaptureDrawList(repair: false)!;
            Check(list, surface);
        }
        finally
        {
            surface.DisableRecording();
        }
    }

    /// <summary>Throws when <paramref name="list"/> does not reproduce <paramref name="surface"/> exactly.</summary>
    public static void Check(DrawList list, Surface surface)
    {
        Interlocked.Increment(ref s_checks);
        var replay = DrawListReplayer.Replay(list).Pixels;
        var actual = surface.Image.Pixels;
        for (int i = 0; i < actual.Length; i++)
            if (replay[i] != actual[i])
            {
                int n = 0;
                for (int j = i; j < actual.Length; j++) if (replay[j] != actual[j]) n++;
                throw new InvalidOperationException(
                    $"Draw list is not exact: {n} pixels differ, first at ({i % surface.Width},{i / surface.Width}) " +
                    $"recorded {replay[i]} vs rendered {actual[i]} ({list.Commands.Count} commands).");
            }
        if (list.RepairedPixels != 0) throw new InvalidOperationException($"Draw list needed {list.RepairedPixels} repaired pixels.");
    }
}
