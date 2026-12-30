using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Turn;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Ai;

/// <summary>A computer-controlled European player: one call per nation turn.</summary>
public interface IAiPlayer
{
    /// <summary>FUN_0004cc12(n): runs the whole turn of computer nation <paramref name="nation"/>.</summary>
    void TakeTurn(AiContext context, int nation);
}

/// <summary>
/// hunk83 FUN_0004cc12(n): the computer player's turn. Runs the colony AI on every own colony (FUN_0004ba1e →
/// FUN_0005c9a8) while tallying the goods the colonies want (0x8250E), subtracts the cargo already aboard ships,
/// lets relations with Europeans at war drift back to peace, does the Europe business (FUN_0004ba2e), rebuilds the
/// goal lists (FUN_00045f38, FUN_00046700) and then moves units with FUN_0004b86a until none can move: each pass
/// walks the units from the last to the first; in the first pass only wagon trains, treasure and artillery move.
/// The screen updates, the "show computer moves" path and the key polling of the original have no headless effect.
/// </summary>
public sealed class AiPlayer : IAiPlayer
{
    public static readonly AiPlayer Instance = new();

    /// <summary>Repeated dispatches of the same unit before its moves are ended (0x81EAA &gt; 20).</summary>
    public const int StallLimit = 20;

    public void TakeTurn(AiContext c, int n)
    {
        var s = c.Ai;
        var h = c.Header;
        var st = c.State;
        s.StallUnit = -1;
        s.Withdrawn = false;
        c.Natives.Randomize();          // FUN_00040402
        h.CurrentPlayer = (short)n;

        Array.Clear(s.WantedGoods);
        s.GrowingColonies[n] = 0;
        s.ArmedAreas = 0;
        for (int a = 0; a < 16; a++)
            if ((c.Reports.Data80902[a] & 8) != 0) s.ArmedAreas++;

        for (int i = 0; i < h.ColonyCount && i < st.Colonies.Count; i++)
        {
            var col = st.Colonies[i];
            if ((int)col.Owner != n) continue;
            AiColony.Run(c, i);
            sbyte want = (sbyte)col.Byte8D;
            if (want >= 0) s.WantedGoods[want]++;
            if (want == 15) s.WantedGoods[15]++;
            if (col.Stock[15] == 0) s.WantedGoods[15]++;
            if (col.Stock[8] == 0) s.WantedGoods[8]++;
            if (col.Stock[14] == 0) s.WantedGoods[14]++;
            if ((col.Byte1B & 0x10) != 0) s.GrowingColonies[n]++;
            col.Flags &= 0xDF;
        }
        Array.Copy(s.WantedGoods, s.WantedGoodsTotal, 16);

        for (int i = 0; i < st.Units.Count; i++)
        {
            var u = st.Units[i];
            if ((u.NationByte & 0x0F) != n) continue;
            if (u.Type == UnitType.WagonTrain && (sbyte)u.Home >= 0 && (sbyte)u.Home < st.Colonies.Count)
            {
                var home = st.Colonies[(sbyte)u.Home];
                if ((int)home.Owner == n) home.Flags |= 0x20;
            }
            if (AiContext.IsShip(u.Type))
                for (int slot = 0; slot < u.HoldCount; slot++) s.WantedGoods[(int)u.GetCargoType(slot)]--;
            if (u.Type == UnitType.Pioneer) s.WantedGoods[14]--;
        }

        var nat = c.Nation(n);
        for (int k = 0; k < 4; k++)
        {
            if ((c.Relation(n, k) & 8) != 0 && nat.Bytes40[k] == 0 && c.Random.Next(0, 3) == 0)
                nat.Relations[k] = (byte)((nat.Relations[k] & 0xB7) | 1);
            if (nat.Bytes40[k] != 0) nat.Bytes40[k]--;
        }

        AiEurope.Run(c, n);
        AiGoals.Rebuild(s, n);
        AiPlanner.Plan(c, n);
        MoveUnits(c, n);
    }

    /// <summary>The unit loop of FUN_0004cc12.</summary>
    public static void MoveUnits(AiContext c, int n)
    {
        var s = c.Ai;
        var st = c.State;
        bool moved;
        do
        {
            moved = false;
            for (int pass = 0; pass < 2; pass++)
            {
                moved = false;
                for (int u = st.Units.Count - 1; !moved && u >= 0; u--)
                {
                    if (u >= st.Units.Count) continue;
                    var t = st.Units[u].Type;
                    bool special = t is UnitType.WagonTrain or UnitType.Treasure or UnitType.Artillery;
                    if (pass == 0 && !special) continue;
                    while (u < st.Units.Count && NativeUnitAi.CanMove(c.Natives, u, n))
                    {
                        if (s.StallUnit == u)
                        {
                            if (++s.StallCount > StallLimit) c.Stacks.EndMoves(u);
                        }
                        else
                        {
                            s.StallCount = 0;
                            s.StallUnit = (short)u;
                        }
                        AiUnits.Dispatch(c, u);
                        // The original compares the unit count with a register that holds the nation number unless
                        // the computer's moves are shown (then the unit count before the move): headless, the goal
                        // is only filed when the unit count happens to equal the nation number.
                        if (st.Units.Count == n && special && u < st.Units.Count && !NativeUnitAi.CanMove(c.Natives, u, n))
                        {
                            var unit = st.Units[u];
                            int prio = unit.Type == UnitType.Treasure ? 2 : unit.Type == UnitType.Artillery ? 3 : 1;
                            AiGoals.Add(s, n, unit.X, unit.Y, 2, prio);
                        }
                        moved = true;
                    }
                }
            }
        } while (moved);
    }
}

/// <summary><see cref="IComputerPlayer"/> adapter that runs <see cref="AiPlayer"/> on the session's AI context.</summary>
public sealed class AiComputerPlayer : IComputerPlayer
{
    private readonly IAiPlayer _player;

    public AiComputerPlayer(IAiPlayer? player = null) => _player = player ?? AiPlayer.Instance;

    public void NationTurn(GameSession session, int nation)
    {
        _player.TakeTurn(session.Ai, nation);
        session.DrainModuleEvents();
    }
}
