using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Turn;

/// <summary>What the turn loop is waiting for when <see cref="TurnSequencer.Run"/> returns.</summary>
public enum TurnPhase
{
    /// <summary>The active unit (header ActiveUnit) waits for a player command (FUN_0002090e).</summary>
    UnitCommand,
    /// <summary>No unit can move: the "end of turn" state (Words49E[2] = 1); any command or End Turn.</summary>
    EndOfTurn,
    /// <summary>The game is over (Words49E[0] = 0).</summary>
    GameOver,
}

/// <summary>
/// The main game loop FUN_00038e1e (hunk64) as a resumable state machine: per game turn the ranking
/// (FUN_00061514), full moves for every unit, the native turn (FUN_00057e0e), then each European nation in order
/// 0..3: its upkeep (FUN_0003f6ea) and either the computer's turn (FUN_0004cc12) or the human loop (FUN_00020c3e,
/// <see cref="HumanTurn"/>), with the autosaves of the original; finally the calendar
/// (<see cref="CalendarLogic.AdvanceTurn"/>) and the end-of-game checks (<see cref="EndGameLogic.CheckEnd"/>).
/// </summary>
public sealed class TurnSequencer
{
    private enum Stage { TurnStart, Nation, Human, NationEnd, TurnEnd }

    private readonly GameSession _s;
    private Stage _stage = Stage.TurnStart;
    private int _nation;
    private int _humans;

    internal TurnSequencer(GameSession session, bool resumed)
    {
        _s = session;
        Resumed = resumed;
        Human = new HumanTurn(session);
    }

    /// <summary>
    /// 0x76C73: the game continues a loaded save; the turn-start work and the upkeep of the nation that was saved
    /// are not repeated, and nations before it are skipped.
    /// </summary>
    public bool Resumed { get; private set; }

    /// <summary>The human interaction loop of the current nation.</summary>
    public HumanTurn Human { get; }

    /// <summary>Number of completed game turns (calendar advances) since the session started.</summary>
    public int TurnsCompleted { get; private set; }

    private GameHeader H => _s.State.Header;

    /// <summary>
    /// Runs the game until a human decision is needed (or the game ends). Questions inside the turn are answered
    /// synchronously through <see cref="IGameDecisions"/>.
    /// </summary>
    public TurnPhase Run()
    {
        while (true)
        {
            if (H.Words49E[0] == 0 && _stage != Stage.TurnEnd) return TurnPhase.GameOver;
            switch (_stage)
            {
                case Stage.TurnStart:
                    // FUN_00038e1e 0x38EB6..0x38F40.
                    if (!Resumed)
                    {
                        H.Words49E[2] = 0;
                        UpdateRanking();
                        _s.Commands.ResetMoves();
                        H.ViewNation = H.Word480 >= 0 ? H.Word480 : H.HumanNation;
                        NativeTurns();
                    }
                    _nation = 0;
                    _humans = 0;
                    _stage = Stage.Nation;
                    break;

                case Stage.Nation:
                    if (_nation >= GameState.PlayerCount)
                    {
                        _stage = Stage.TurnEnd;
                        break;
                    }
                    if (Resumed && _nation < H.CurrentPlayer)
                    {
                        _nation++;
                        break;
                    }
                    StartNation(_nation);
                    break;

                case Stage.Human:
                    if (Human.Step()) return H.Words49E[2] != 0 ? TurnPhase.EndOfTurn : TurnPhase.UnitCommand;
                    _humans++;
                    _stage = Stage.NationEnd;
                    break;

                case Stage.NationEnd:
                    Resumed = false;
                    H.Words49E[2] = 0;
                    _nation++;
                    _stage = Stage.Nation;
                    break;

                case Stage.TurnEnd:
                    // 0x38FF0: without a human nation the original shows the map until a key is pressed
                    // (spectator mode); headless there is nothing to wait for.
                    _stage = Stage.TurnStart;
                    if (H.Words49E[0] == 0) return TurnPhase.GameOver;
                    _s.Calendar.AdvanceTurn();
                    TurnsCompleted++;
                    _s.EndGame.CheckEnd();
                    _s.DrainModuleEvents();
                    if (_s.Politics.ScoringPending)
                    {
                        _s.Autosave(10);
                        // DEVIATION: the original reboots into the final scoring; here it runs in place.
                        _s.EndGame.RunPendingScoring();
                        _s.DrainModuleEvents();
                    }
                    break;
            }
        }
    }

    private void StartNation(int n)
    {
        H.CurrentPlayer = (short)n;
        var player = _s.State.Players[n];
        if (!Resumed && player.Control != PlayerControl.Withdrawn) Upkeep(n);
        if (H.Words49E[0] == 0)
        {
            _stage = Stage.NationEnd;
            return;
        }
        if (player.Control == PlayerControl.Computer)
        {
            if (n == H.HumanNation && (H.GameFlags & 0x400) != 0) _s.Autosave(AutosaveSlot());
            _s.Computer.NationTurn(_s, n);
            _s.DrainModuleEvents();
            _stage = Stage.NationEnd;
        }
        else if (player.Control == PlayerControl.Human)
        {
            H.ViewNation = (short)n;
            if ((H.GameFlags & 0x400) != 0) _s.Autosave(AutosaveSlot());
            _s.Independence.OfferMercenaries();
            _s.DrainModuleEvents();
            Human.Begin();
            _stage = Stage.Human;
        }
        else _stage = Stage.NationEnd;
    }

    /// <summary>0x38F8A: slot 8 every tenth year in spring (after turn 2), otherwise slot 9.</summary>
    private int AutosaveSlot() => H.Year % 10 == 0 && H.Season == Season.Spring && H.Turn > 2 ? 8 : 9;

    /// <summary>
    /// FUN_00061514: ranking of the European nations (0x82770) by gold/100 + 2 × colonies (0x806A8) + colonists
    /// (0x806B4) + land attack strength (0x806C4), sorted ascending by FUN_000136dc: rank 0 is the weakest.
    /// </summary>
    public void UpdateRanking()
    {
        var rep = _s.State.Reports;
        var order = new byte[4];
        var keys = new ushort[4];
        for (int n = 0; n < 4; n++)
        {
            order[n] = (byte)n;
            keys[n] = (ushort)(rep.Words806C4[n] + _s.State.Nations[n].Gold / 100 + rep.ColoniesPerNation[n] * 2
                               + rep.PerNation806AC[2][n]);
        }
        IndependenceLogic.SortByKey(order, keys, 4);
        for (int i = 0; i < 4; i++)
        {
            _s.Natives.Ranking[order[i]] = (byte)i;
            _s.Ai.Natives.Ranking[order[i]] = (byte)i;
        }
    }

    /// <summary>
    /// FUN_00057e0e: the native turn. The tribes' per-turn counters (+0x2E..+0x35) are cleared, every tribe still
    /// in the game (byte 3 bit 7 clear) takes its turn (FUN_00057ae8, with the braves' moves), and finally tiles
    /// worked by a colony but owned by a tribe and not occupied are given back to the colony owner.
    /// </summary>
    public void NativeTurns()
    {
        var st = _s.State;
        var ctx = _s.Natives;
        foreach (var t in st.Tribes)
            for (int i = 18; i < 22 && i < t.Words0A.Length; i++) t.Words0A[i] = 0;
        var braves = new UnitMoverNativeServices(_s.Mover, _s.GoTo, _s.Services);
        for (int t = 0; t < st.Tribes.Length; t++)
        {
            if ((st.Tribes[t].Bytes00[3] & 0x80) != 0) continue;
            NativeTurn.TribeTurn(ctx, t, braves);
            _s.DrainModuleEvents();
        }
        var map = _s.Map;
        foreach (var c in st.Colonies)
        {
            int r = ColonyTables.RadiusTiles[_s.Colonies.RadiusClass(c)];
            for (int i = 0; i < r; i++)
            {
                if ((sbyte)c.TileWorkers[i] < 0) continue;
                int x = c.X + Directions.Dx20(i), y = c.Y + Directions.Dy20(i);
                int owner = (sbyte)map.Owner(x, y);
                if (owner > 3 && owner != (int)c.Owner && TileOwners.Occupant(map, x, y) < 0)
                    map.SetOwner(x, y, (int)c.Owner);
            }
        }
    }

    /// <summary>
    /// FUN_0003f6ea(n): a nation's start-of-turn upkeep, in the original order: units (exploring, converts, ship
    /// repairs), specialist counts, immigration and the King (FUN_00072e0a), the high seas, colonies (last first),
    /// report counters, the political turn and the King's frigate offer.
    /// </summary>
    public void Upkeep(int n)
    {
        var st = _s.State;
        bool human = _s.Politics.IsHuman(n);
        bool refit = _s.Commands.NationTurnUpkeep(n, _s.Sight);
        _s.DrainModuleEvents();
        _s.Colonies.RefreshSpecialistCounts(n);

        bool openEurope = false;
        if ((H.GameFlags & 1) == 0) openEurope = Immigration(n, human);

        _s.Transit.ProcessTurn(n);
        _s.DrainModuleEvents();
        if (human && (openEurope || refit))
            _s.Post(new GameMessage(GameMessageKind.Screen, null, n) { Screen = GameScreen.Europe });

        st.Nations[n].Words0C[1] = 0;
        for (int i = st.Colonies.Count - 1; i >= 0; i--)
        {
            if (i >= st.Colonies.Count || (int)st.Colonies[i].Owner != n) continue;
            _s.BeginColonyTurn(i);
            _s.ColonyTurn.Process(i);
            _s.DrainColonyEvents();
            _s.EndColonyTurn();
        }
        Ai.AiStatistics.Recompute(_s.Ai, n);
        _s.Independence.PoliticalTurn(n);
        _s.DrainModuleEvents();
        _s.King.KingFrigate(n, _s.Ai.Ai.ThreatenedColonies, _s.Ai.Ai.PrivateerThreatened);
        _s.DrainModuleEvents();
    }

    /// <summary>
    /// FUN_00072e0a(n): crosses and immigration (EuropeDocks.ProcessImmigration, which also moves the market),
    /// the UNREST notice and TUTORIAL5 hint for a human, then the King's turn (<see cref="KingLogic.KingTurn"/>). Returns true when
    /// the Europe screen should open (an immigrant appeared and a ship with free holds waits in Europe).
    /// </summary>
    private bool Immigration(int n, bool human)
    {
        var st = _s.State;
        Func<int>? choose = null;
        if (human)
            choose = () =>
            {
                var q = new GameMessage(GameMessageKind.Question, "RECRUITCHOOSE", n)
                    .S(0, _s.Rules.Nations[n].HomePort);
                for (int k = 0; k < 3; k++) q.Options.Add(JobName(st.Nations[n].Bytes02[k]));
                return Math.Clamp(_s.Ask(q) - 1, 0, 2);
            };
        var res = _s.Docks.ProcessImmigration(n, choose);
        bool exceeded = res.Immigrated || res.Crosses > res.Threshold;
        bool open = false;
        if (exceeded && human)
            _s.Post(new GameMessage(GameMessageKind.Sound, null, n) { Sound = 2, Music = 2 });
        if (res.Immigrated && res.Unit >= 0 && human && !_s.Natives.HasFather(n, FoundingFather.WilliamBrewster))
        {
            _s.Post(new GameMessage(GameMessageKind.Info, "UNREST", n) { Unit = res.Unit }
                .S(0, _s.Rules.Nations[n].HomePort).S(1, JobName((int)res.Job)));
            if ((H.GameFlags & 0x80) != 0 && (H.OptionFlags & 0x100) == 0)   // byte 0x7A462 bit 0
            {
                // The original's popup reuses the %STRING0/%STRING1 buffers just filled for UNREST.
                _s.Post(new GameMessage(GameMessageKind.Info, "TUTORIAL5", n)
                    .S(0, _s.Rules.Nations[n].HomePort).S(1, JobName((int)res.Job)));
                H.OptionFlags |= 0x100;
            }
        }
        if (exceeded && human)
            foreach (var u in st.Units)
            {
                if ((u.NationByte & 0x0F) != n || !EuropeTiles.IsInEurope(u) || !UnitContext.IsShip(u.Type)) continue;
                if ((u.Byte04 & 0x80) != 0 || _s.Rules.Units[(int)u.Type].Holds == 0) continue;
                open = true;
                break;
            }
        _s.DrainModuleEvents();
        _s.King.KingTurn(n);
        _s.DrainModuleEvents();
        return open;
    }

    private string JobName(int job) => job >= 0 && job < _s.Rules.Jobs.Count ? _s.Rules.Jobs[job].Name : job.ToString();
}
