using Colonization.Game.Logic.Ai;
using Colonization.Game.Logic.Natives;

namespace Colonization.Game.Logic.Game;

/// <summary>
/// The port's <see cref="State.GameState.Extension"/> block: what the original keeps only in RAM across turns (BSS
/// globals that FUN_00031d30 does not write), so that a reloaded game replays exactly like the session that saved
/// it. The original loader FUN_00032b02 instead reseeds from the timer (FUN_00040402) and keeps whatever planning
/// state was in memory; that is still what happens for original saves without the block.
/// </summary>
public static class SessionRuntime
{
    private const int Version = 1;

    public static byte[] Capture(GameSession s)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms))
        {
            w.Write(Version);
            w.Write(s.Random.Seed);                       // 0x79268
            WriteNatives(w, s.Natives);
            WriteNatives(w, s.Ai.Natives);
            s.Ai.Ai.Write(w);
        }
        return ms.ToArray();
    }

    /// <summary>Restores a captured block into <paramref name="s"/>; false if the block is not understood.</summary>
    public static bool Restore(GameSession s, byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        try
        {
            if (r.ReadInt32() != Version) return false;
            s.Random.Seed = r.ReadUInt16();
            ReadNatives(r, s.Natives);
            ReadNatives(r, s.Ai.Natives);
            s.Ai.Ai.Read(r);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }

    private static void WriteNatives(BinaryWriter w, NativeContext n)
    {
        w.Write(n.RumourCounter);                         // 0x777F4
        w.Write(n.CibolaCounter);                         // 0x777F5
        w.Write(n.Ranking);                               // 0x82770
    }

    private static void ReadNatives(BinaryReader r, NativeContext n)
    {
        n.RumourCounter = r.ReadByte();
        n.CibolaCounter = r.ReadByte();
        r.ReadBytes(n.Ranking.Length).CopyTo(n.Ranking, 0);
    }
}
