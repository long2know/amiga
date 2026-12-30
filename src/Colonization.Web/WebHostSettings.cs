namespace Colonization.Web;

/// <summary>Server settings (configuration section "Colonization", env vars Colonization__MaxSessions etc.).</summary>
public sealed class WebHostSettings
{
    public const string Section = "Colonization";

    public string? AssetDirectory { get; set; }

    /// <summary>Path to Colonization_v1.1_AGA_0452.lha or the extracted folder (else $COLONIZATION_DATA / search).</summary>
    public string? DataPath { get; set; }
    /// <summary>HD pack directory served at /hdpack/ for the Enhanced display mode (else $COLONIZATION_HDPACK or
    /// <c>enhanced-pack/</c> next to the data; none: clients upscale the original graphics).</summary>
    public string? HdPackPath { get; set; }
    /// <summary>Concurrent game sessions (connected or waiting for a reconnect).</summary>
    public int MaxSessions { get; set; } = 16;
    /// <summary>How long a disconnected session is kept for a reconnect before it is discarded.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(10);
    /// <summary>Connected sessions without any input for this long are closed.</summary>
    public TimeSpan InactivityTimeout { get; set; } = TimeSpan.FromHours(2);
    /// <summary>Mixer / stream rate; must be a multiple of 50 (one tick = rate/50 frames).</summary>
    public int AudioSampleRate { get; set; } = 22050;
    /// <summary>Ticks per audio packet (2 = 40 ms).</summary>
    public int AudioPacketTicks { get; set; } = 2;
    /// <summary>Audio packets queued per connection before the oldest are dropped (~1 s).</summary>
    public int AudioQueuePackets { get; set; } = 25;
    /// <summary>Frames sent but not yet acknowledged by the client before further frames are skipped.</summary>
    public int MaxFramesInFlight { get; set; } = 3;
    /// <summary>If non-empty, WebSocket Origin headers must match one of these (e.g. "https://example.org").</summary>
    public string[] AllowedOrigins { get; set; } = [];
    /// <summary>Exposes /debug/sessions (state hashes, input log) for automated tests. Never enable publicly.</summary>
    public bool EnableDebugEndpoints { get; set; }
    /// <summary>Root of the save folders (COLONIZATIONSAVES:): <c>clients/&lt;hash&gt;</c> per browser (persistent, see
    /// <see cref="Sessions.SaveStore"/>) and <c>sessions/&lt;id&gt;</c> for clients without an id (removed with the
    /// session). Default: "saves" under the application directory.</summary>
    public string? SaveDirectory { get; set; }
    /// <summary>Largest save file accepted by upload.</summary>
    public int MaxSaveFileBytes { get; set; } = 1 << 20;
    /// <summary>A browser's save folder is deleted after this long without any change.</summary>
    public TimeSpan SaveRetention { get; set; } = TimeSpan.FromDays(180);
    /// <summary>Interval of the idle-session sweep.</summary>
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromSeconds(10);

    public void Validate()
    {
        if (AudioSampleRate < 8000 || AudioSampleRate > 48000 || AudioSampleRate % 50 != 0)
            throw new InvalidOperationException("Colonization:AudioSampleRate must be 8000-48000 and a multiple of 50.");
        if (MaxSessions < 1) throw new InvalidOperationException("Colonization:MaxSessions must be at least 1.");
        if (AudioPacketTicks < 1 || AudioPacketTicks > 10) throw new InvalidOperationException("Colonization:AudioPacketTicks must be 1-10.");
        if (MaxFramesInFlight < 1) throw new InvalidOperationException("Colonization:MaxFramesInFlight must be at least 1.");
    }
}
