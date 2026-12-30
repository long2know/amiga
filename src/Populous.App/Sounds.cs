using Populous.Game;
using Raylib_cs;

namespace Populous.App;

internal sealed class Sounds : IDisposable
{
    private readonly Dictionary<string, Sound> clips = new();
    public bool Muted { get; private set; }
    public bool Playing(string name) => clips.TryGetValue(name, out var sound) && Raylib.IsSoundPlaying(sound);

    public Sounds(GameData data)
    {
        Raylib.InitAudioDevice();
        if (!Raylib.IsAudioDeviceReady()) return;
        foreach (var (name, bytes) in Audio.Decode(data.Read))
        {
            var wave = Raylib.LoadWaveFromMemory(".wav", bytes);
            var sound = Raylib.LoadSoundFromWave(wave);
            Raylib.UnloadWave(wave);
            if (Raylib.IsSoundValid(sound)) clips.Add(name, sound);
        }
    }

    public void Play(string name)
    {
        if (!Muted && clips.TryGetValue(name, out var sound)) Raylib.PlaySound(sound);
    }

    public void Update(bool music)
    {
        if (Raylib.IsKeyPressed(KeyboardKey.F2))
        {
            Muted = !Muted;
            if (Muted)
                foreach (var sound in clips.Values) Raylib.StopSound(sound);
        }
        if (Muted || !clips.TryGetValue("music", out var track)) return;
        if (clips.TryGetValue("intro0", out var intro) && Raylib.IsSoundPlaying(intro))
        {
            if (music) return;
            Raylib.StopSound(intro);
        }
        if (music && !Raylib.IsSoundPlaying(track)) Raylib.PlaySound(track);
        if (!music && Raylib.IsSoundPlaying(track)) Raylib.StopSound(track);
    }

    public void Dispose()
    {
        foreach (var sound in clips.Values) Raylib.UnloadSound(sound);
        if (Raylib.IsAudioDeviceReady()) Raylib.CloseAudioDevice();
    }
}
