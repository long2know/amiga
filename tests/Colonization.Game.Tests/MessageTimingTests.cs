using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Combat;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Logic.Turn;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.World;
using Xunit;

namespace Colonization.Game.Tests;

/// <summary>
/// Every message the original shows modally is shown when it is posted, the logic waiting behind it: the state seen
/// with the message is the state of that moment (nothing posted after it, the unit not yet on its new tile...).
/// </summary>
public class MessageTimingTests
{
    private sealed class Recorder : IGameDecisions
    {
        public readonly AutoDecisions Auto = new() { Answers = { ["SAILHOME"] = 2, ["LANDFALL"] = 2, ["LANDFALL2"] = 2 } };
        public GameSession? Session;
        public readonly List<string> Failures = [];
        public int Moves, ForeignMoves, ColonyScreens, Built, Cues, Shown;

        private readonly HashSet<GameMessage> _asked = [];

        /// <summary>A colony notice with "Zoom to colony." is a question: asked before it is queued.</summary>
        public int Ask(GameMessage message)
        {
            if (message.ZoomChoice)
            {
                foreach (var q in Session!.DrainEvents())
                    if (q.IsModal && !_asked.Contains(q)) Failures.Add($"{q} not shown before {message}");
                _asked.Add(message);
                Inspect(message);
            }
            return Auto.Ask(message);
        }

        public string Enter(GameMessage message, string proposed) => Auto.Enter(message, proposed);

        public void Show(GameMessage m)
        {
            var s = Session!;
            Shown++;
            var queued = s.DrainEvents();
            if (queued.Count == 0 || !ReferenceEquals(queued[^1], m))
                Failures.Add($"{m} shown after later messages: {string.Join(", ", queued)}");
            Assert.True(m.IsModal);
            Inspect(m);
        }

        private void Inspect(GameMessage m)
        {
            var s = Session!;
            var st = s.State;
            switch (m.Kind)
            {
                case GameMessageKind.Move:
                    Moves++;
                    var u = st.Units[m.Unit];
                    if ((u.NationByte & 0x0F) != st.Header.ViewNation) ForeignMoves++;
                    // FUN_00023dd4: the unit slides before it is placed on the new tile.
                    if (u.X == m.X && u.Y == m.Y) Failures.Add($"{m}: unit {m.Unit} already on {m.X},{m.Y}");
                    if (m.Payload is not CombatPresentation p || p.FromX != m.Numbers[0] || p.X != m.X)
                        Failures.Add($"{m}: bad presentation");
                    break;
                case GameMessageKind.Screen when m.Screen == GameScreen.Colony && m.Colony >= 0:
                    ColonyScreens++;
                    var c = st.Colonies[m.Colony];
                    if (TileOwners.ColonyOwner(s.Map, c.X, c.Y) < 0) Failures.Add($"{m}: colony {c.Name} not on the map");
                    c.Hammers = 400;   // something gets built in its next turn
                    break;
                case GameMessageKind.Colony when m.Key == "BUILT":
                    Built++;
                    // FUN_0005f1b8 runs in the colony's turn right after the hammers were spent.
                    if (st.Colonies[m.Colony].Hammers != 0) Failures.Add($"{m}: hammers not spent yet");
                    break;
                case GameMessageKind.Sound:
                    Cues++;
                    break;
            }
        }
    }

    [UiDataFact]
    public void ModalMessagesAreShownWhenPostedWithTheStateOfThatMoment()
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var state = new NewGameSetup(assets, rules, new GameRandom(42), () => 99).Create(new NewGameOptions(false,
            Difficulty.Conquistador, Nation.France, "Tester",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 }));
        state.Header.GameFlags |= 0xC000;   // show foreign and native moves
        var rec = new Recorder();
        var s = new GameSession(state, rules, new GameRandom(7), new GameSessionOptions
        {
            Decisions = rec, Ticks = () => 1234, ColonyNames = ColonyNames.Load(assets),
        });
        rec.Session = s;
        var rnd = new Random(1);
        var phase = s.Run();
        for (int commands = 0; phase != TurnPhase.GameOver && s.Turn.TurnsCompleted < 60; commands++)
        {
            Assert.True(commands < 200_000);
            if (phase == TurnPhase.EndOfTurn) { phase = s.EndTurn(); continue; }
            var u = s.State.Units[s.ActiveUnit];
            int r = rnd.Next(20);
            if (r == 0 && !s.Map.IsWater(u.X, u.Y)) s.BuildColony();
            else if (r == 1) s.Skip();
            else s.Move((Direction)rnd.Next(8));
            phase = s.Phase;
            s.DrainEvents();
        }
        Assert.Empty(rec.Failures);
        Assert.True(rec.Moves > 100, $"moves {rec.Moves}");
        Assert.True(rec.ForeignMoves > 0, "no AI move shown");
        Assert.True(rec.ColonyScreens > 0, "no colony founded");
        Assert.True(rec.Built > 0, "nothing built");
    }

    /// <summary>Answers "Zoom to colony." to the first notice of every second colony turn and records the flow.</summary>
    private sealed class ZoomRecorder : IGameDecisions
    {
        public readonly AutoDecisions Auto = new() { Answers = { ["SAILHOME"] = 2, ["LANDFALL"] = 2, ["LANDFALL2"] = 2 } };
        public GameSession? Session;
        public readonly List<string> Failures = [];
        public readonly HashSet<string> Keys = [];
        public int Zooms, Screens, Choices;
        private int _zoomed = -1;
        private bool _zoom;

        public int Ask(GameMessage m)
        {
            if (m.Kind != GameMessageKind.Colony) return Auto.Ask(m);
            Record(m);
            Choices++;
            if (_zoomed >= 0) Failures.Add($"{m}: choices again after zooming to colony {_zoomed}");
            if (!m.ZoomChoice) Failures.Add($"{m}: asked without the zoom choice");
            _zoom = !_zoom;
            if (!_zoom) return 1;
            Zooms++;
            _zoomed = m.Colony;
            return 2;
        }

        public string Enter(GameMessage message, string proposed) => Auto.Enter(message, proposed);

        public void Show(GameMessage m)
        {
            Session!.DrainEvents();
            if (m.Kind == GameMessageKind.Colony && m.Key != null) Record(m);
            if (m.Kind == GameMessageKind.Screen && Equals(m.Payload, GameSession.ZoomToColony))
            {
                Screens++;
                if (m.Colony != _zoomed) Failures.Add($"{m}: zoomed to {_zoomed}, opens {m.Colony}");
                _zoomed = -1;
            }
        }

        private void Record(GameMessage m)
        {
            Keys.Add(m.Key!);
            if (UiData.Dialogs.Text.Section(m.Key!) == null) Failures.Add($"{m.Key}: no GameENG section");
            if (m.Key == "VANISH") return;
            var c = Session!.State.Colonies[m.Colony];
            if ((m.X, m.Y) != (c.X, c.Y)) Failures.Add($"{m}: not placed on {c.Name}");
            if (m.ZoomChoice && _zoomed >= 0) Failures.Add($"{m}: choices after zooming");
        }
    }

    /// <summary>
    /// FUN_0005f834 / hunk93_start: a human colony's turn shows its notices (SoL, training, shortages, cargo, building)
    /// over the colony with "Continue turn." / "Zoom to colony."; zooming drops the choices for the rest of that
    /// colony's turn and opens the colony screen at its end (FUN_0006c44a).
    /// </summary>
    [UiDataFact]
    public void ColonyNoticesOfferZoomToColonyThatOpensTheColonyAfterItsTurn()
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var state = new NewGameSetup(assets, rules, new GameRandom(42), () => 99).Create(new NewGameOptions(false,
            Difficulty.Conquistador, Nation.France, "Tester",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 }));
        var rec = new ZoomRecorder();
        var s = new GameSession(state, rules, new GameRandom(7), new GameSessionOptions
        {
            Decisions = rec, Ticks = () => 1234, ColonyNames = ColonyNames.Load(assets),
        });
        rec.Session = s;
        var rnd = new Random(1);
        var phase = s.Run();
        for (int commands = 0; phase != TurnPhase.GameOver && s.Turn.TurnsCompleted < 80; commands++)
        {
            Assert.True(commands < 200_000);
            if (phase == TurnPhase.EndOfTurn) { phase = s.EndTurn(); continue; }
            var u = s.State.Units[s.ActiveUnit];
            int r = rnd.Next(20);
            if (r == 0 && !s.Map.IsWater(u.X, u.Y)) s.BuildColony();
            else if (r == 1) s.Skip();
            else s.Move((Direction)rnd.Next(8));
            phase = s.Phase;
            s.DrainEvents();
        }
        Assert.Empty(rec.Failures);
        Assert.True(rec.Zooms > 0 && rec.Screens == rec.Zooms, $"zooms {rec.Zooms}, screens {rec.Screens}");
        // Notices the port did not show before (only BUILT/NEWCOLONIST/FOODLOW/... were).
        Assert.Contains(rec.Keys, k => k.StartsWith("CARGOREADY") || k.StartsWith("SONS") || k.StartsWith("TRAIN")
                                       || k.StartsWith("SPOIL") || k.StartsWith("NEEDTOOLS") || k is "LUMBER" or "INEFFICIENT");

        // Colony Report Options (0x7A460): a set bit hides that report; TRAINFAIL and spoilage are always shown.
        var c = s.State.Colonies.Select((col, i) => (col, i)).First(p => p.col.Owner == Nation.France).i;
        var cargo = new ColonyEvent(ColonyEventKind.StockThreshold, c, Goods.Furs, 100, Extra: 100);
        var tools = new ColonyEvent(ColonyEventKind.NeedTools, c, Extra: 0);
        var taught = new ColonyEvent(ColonyEventKind.ColonistTaught, c, Extra: (int)Job.Criminal);
        Assert.Equal(["CARGOREADY1", "NEEDTOOLS0", "TRAINCRIMINAL"],
            [s.ColonyNoticeKey(cargo), s.ColonyNoticeKey(tools), s.ColonyNoticeKey(taught)]);
        s.Header.Flags460 = 4 | 0x10 | 0x80;
        Assert.Equal([null, null, null], [s.ColonyNoticeKey(cargo), s.ColonyNoticeKey(tools), s.ColonyNoticeKey(taught)]);
        Assert.Equal("TRAINFAIL", s.ColonyNoticeKey(new ColonyEvent(ColonyEventKind.NoStudents, c)));
        s.State.Colonies[c].Bytes95[0] = 2;
        Assert.Equal("SPOIL4", s.ColonyNoticeKey(new ColonyEvent(ColonyEventKind.GoodsSpoiled, c, Goods.Furs, 20, Extra: 2)));
    }
}
