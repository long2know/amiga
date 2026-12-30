using Colonization.Game.Engine;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.Ui.Screens.NewGame;
using Colonization.Game.Ui.Screens.Pedia;
using Colonization.Game.Ui.Screens.Reports;
using Colonization.Game.Ui.Screens.Woodcuts;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>The map's menu commands and unit orders (FUN_0001fd9e) carried out on the running game.</summary>
public sealed partial class GameController
{
    /// <summary>Stand-in choice for "Nothing" in the OVERBOARD list.</summary>
    private const int NothingChoice = 99;

    private bool HumanTurn => !Busy && Session.CurrentHumanNation >= 0 && Session.Phase != Logic.Turn.TurnPhase.GameOver;

    private bool OwnUnit(int unit) =>
        unit >= 0 && unit < State.Units.Count && unit == H.ActiveUnit && (int)State.Units[unit].Owner == Player;

    private int ColonyAt(int x, int y) =>
        State.Colonies.FindIndex(c => c.X == x && c.Y == y && (int)c.Owner == Player);

    private int UnitColony(int unit) => ColonyAt(State.Units[unit].X, State.Units[unit].Y);

    private int Holds(Unit u) => UnitCargo.Holds(_rules, u);

    public CommandState GetCommandState(MapCommand command, int unit)
    {
        switch (command)
        {
            case MapCommand.ExitToDos or MapCommand.Retire or MapCommand.MovePieces or MapCommand.ViewPieces
                or MapCommand.FindColony or MapCommand.ZoomIn or MapCommand.ZoomOut or MapCommand.Zoom0
                or MapCommand.Zoom1 or MapCommand.Zoom2 or MapCommand.Zoom3 or MapCommand.ShowHiddenTerrain
                or MapCommand.CenterView or MapCommand.GameOptions or MapCommand.ColonyReportOptions
                or MapCommand.SoundOptions or MapCommand.PickMusic or MapCommand.SaveGame or MapCommand.LoadGame
                or MapCommand.TerrainInformation or MapCommand.ReligiousAdviser or MapCommand.ContinentalCongress
                or MapCommand.LaborAdviser or MapCommand.EconomicAdviser or MapCommand.ColonyAdviser
                or MapCommand.NavalAdviser or MapCommand.ForeignAffairs or MapCommand.IndianAdviser
                or MapCommand.ColonizationScore or MapCommand.PediaCargo or MapCommand.PediaUnits
                or MapCommand.PediaTerrain or MapCommand.PediaSkills or MapCommand.PediaBuildings
                or MapCommand.PediaFathers:
                return CommandState.Enabled;
            case MapCommand.EuropeanStatus or MapCommand.EditTradeRoute or MapCommand.CreateTradeRoute
                or MapCommand.DeleteTradeRoute:
                return HumanTurn ? CommandState.Enabled : CommandState.Disabled;
            case MapCommand.DeclareIndependence:
                return HumanTurn && !Session.Politics.Declared ? CommandState.Enabled : CommandState.Disabled;
        }
        if (!HumanTurn || !OwnUnit(unit)) return command >= MapCommand.Activate ? CommandState.Disabled : CommandState.Hidden;
        var u = State.Units[unit];
        bool ship = UnitContext.IsShip(u.Type);
        bool onMap = Session.Map.InBounds(u.X, u.Y);
        int colony = UnitColony(unit);
        bool carrier = Holds(u) > 0;
        bool land = !ship && u.Type != UnitType.Treasure;
        bool settler = land && u.Type is not (UnitType.WagonTrain or UnitType.Artillery) && (byte)u.Type < 0x13 &&
                       u.Type != UnitType.Treasure;
        CommandState When(bool b) => b ? CommandState.Enabled : CommandState.Disabled;
        CommandState ShowIf(bool b) => b ? CommandState.Enabled : CommandState.Hidden;
        bool forest = onMap && Session.Map.EffectiveType(u.X, u.Y) is >= 8 and <= 23;
        return command switch
        {
            MapCommand.Activate or MapCommand.Wait or MapCommand.NoOrders or MapCommand.Sentry => CommandState.Enabled,
            MapCommand.Fortify or MapCommand.FortifyAlt => When(onMap),
            MapCommand.BuildColony => ShowIf(settler && colony < 0),
            MapCommand.JoinColony => ShowIf(settler && colony >= 0),
            MapCommand.ClearForest => ShowIf(u.Type == UnitType.Pioneer && forest),
            MapCommand.PlowFields => ShowIf(u.Type == UnitType.Pioneer && !forest),
            MapCommand.BuildRoad => ShowIf(u.Type == UnitType.Pioneer),
            MapCommand.LoadCargo or MapCommand.UnloadCargo => ShowIf(carrier && colony >= 0),
            MapCommand.Pillage => CommandState.Hidden,
            MapCommand.GoToPort => ShowIf(ship),
            MapCommand.GoToPlace => ShowIf(!ship),
            MapCommand.TradeRoute => ShowIf(carrier && (ship || u.Type == UnitType.WagonTrain)),
            MapCommand.ReturnToEurope => ShowIf(ship),
            MapCommand.DumpOverboard => ShowIf(carrier && u.HoldCount > 0),
            MapCommand.DisbandUnit => CommandState.Enabled,
            _ => CommandState.Disabled,
        };
    }

    public Scene? Execute(MapCommand command, int unit)
    {
        switch (command)
        {
            case MapCommand.GameOptions: GameOptions(); return null;
            case MapCommand.ColonyReportOptions: ColonyOptions(); return null;
            case MapCommand.SoundOptions: SoundOptions(); return null;
            case MapCommand.PickMusic: PickMusic(); return null;
            case MapCommand.SaveGame: SaveGame(); return null;
            case MapCommand.LoadGame: LoadGame(); return null;
            case MapCommand.DeclareIndependence:
                RunJob(() =>
                {
                    if (Session.Independence.DeclareMenu()) Session.EndTurn();
                });
                return null;
            case MapCommand.Retire: Retire(); return null;
            case MapCommand.EuropeanStatus:
                if (!Busy) OpenEurope();
                return null;
            case MapCommand.TerrainInformation:
            {
                int x = Map.Model.CursorX, y = Map.Model.CursorY;
                if (unit >= 0 && unit < State.Units.Count) (x, y) = (State.Units[unit].X, State.Units[unit].Y);
                if (!Session.Map.InBounds(x, y)) return null;
                return PediaScene.ForTopic(_assets, PediaTopic.Terrain(Session.Map.EffectiveType(x, y)), Player);
            }
            case >= MapCommand.ReligiousAdviser and <= MapCommand.ColonizationScore:
                ReportScenes.Show(_stack, command switch
                {
                    MapCommand.ReligiousAdviser => ReportKind.Religious,
                    MapCommand.ContinentalCongress => ReportKind.Congress,
                    MapCommand.LaborAdviser => ReportKind.Labor,
                    MapCommand.EconomicAdviser => ReportKind.Economic,
                    MapCommand.ColonyAdviser => ReportKind.Colony,
                    MapCommand.NavalAdviser => ReportKind.Naval,
                    MapCommand.ForeignAffairs => ReportKind.Foreign,
                    MapCommand.IndianAdviser => ReportKind.Indian,
                    _ => ReportKind.Score,
                }, ReportContext());
                return null;
            case >= MapCommand.PediaCargo and <= MapCommand.PediaFathers:
                return new PediaScene(_assets, (PediaCategory)(command - MapCommand.PediaCargo), Player);
            case MapCommand.EditTradeRoute: TradeRoutes().Edit(); return null;
            case MapCommand.CreateTradeRoute: TradeRoutes().Create(); return null;
            case MapCommand.DeleteTradeRoute: TradeRoutes().Delete(); return null;
        }
        if (!HumanTurn || !OwnUnit(unit)) return null;
        switch (command)
        {
            case MapCommand.Activate: RunJob(() => Session.Activate(unit)); break;
            case MapCommand.Wait: RunJob(() => Session.Wait()); break;
            case MapCommand.Fortify or MapCommand.FortifyAlt: RunJob(() => Session.Fortify()); break;
            case MapCommand.Sentry: RunJob(() => Session.Sentry()); break;
            case MapCommand.NoOrders: RunJob(() => Session.Skip()); break;
            case MapCommand.BuildColony or MapCommand.JoinColony: RunJob(() => Session.BuildColony()); break;
            case MapCommand.ClearForest or MapCommand.PlowFields: RunJob(() => Session.Plow()); break;
            case MapCommand.BuildRoad: RunJob(() => Session.Road()); break;
            case MapCommand.DisbandUnit: RunJob(() => Session.Disband()); break;
            case MapCommand.ReturnToEurope:
                if (Session.Politics.Declared) _dialogs.Show(_stack, "EUROPENOTLEAVE");
                else GoToEurope(unit);
                break;
            case MapCommand.LoadCargo: LoadCargo(unit); break;
            case MapCommand.UnloadCargo: UnloadCargo(unit); break;
            case MapCommand.DumpOverboard: DumpOverboard(unit); break;
            case MapCommand.TradeRoute: TradeRoutes().Assign(unit); break;
        }
        return null;
    }

    // ---- cargo -----------------------------------------------------------------------------------------------

    /// <summary>
    /// 'L' in a colony: the most valuable goods of the warehouse (sale price × min(stock, 100); tools and muskets
    /// count 1, horses nothing below 102 so the breeding pair stays) are loaded, up to a full hold.
    /// </summary>
    private void LoadCargo(int unit)
    {
        var u = State.Units[unit];
        int colony = UnitColony(unit);
        if (colony < 0) return;
        if (u.HoldCount >= Holds(u))
        {
            ShowText(_labels.Misc[21]);
            return;
        }
        var c = State.Colonies[colony];
        int nation = (int)u.Owner;
        int best = -1, bestScore = 0;
        for (int g = 0; g < 16; g++)
        {
            int stock = c.Stock[g];
            if (stock <= 0 || g == (int)Goods.Food) continue;
            int value = g is (int)Goods.Tools or (int)Goods.Muskets ? 1 : (sbyte)Session.Market.Bid(nation, g) << 4;
            if (g == (int)Goods.Horses && stock < 0x66) value = 0;
            int score = value * Math.Min(stock, 100);
            if (score > bestScore) (best, bestScore) = (g, score);
        }
        if (best < 0)
        {
            ShowText(_labels.Misc[20]);
            return;
        }
        int amount = Math.Min((int)c.Stock[best], 100);
        if (best == (int)Goods.Horses) amount = Math.Min(amount, (int)c.Stock[best] - 2);
        UnitCargo.LoadFromColony(_rules, u, c, (Goods)best, amount);
    }

    /// <summary>
    /// 'U' in a colony: the least valuable hold goes into the warehouse; WAREHOUSEFULL asks first when it would
    /// exceed the capacity.
    /// </summary>
    private void UnloadCargo(int unit)
    {
        var u = State.Units[unit];
        int colony = UnitColony(unit);
        if (colony < 0) return;
        if (u.HoldCount == 0)
        {
            ShowText(_labels.Misc[22]);
            return;
        }
        int nation = (int)u.Owner;
        int slot = -1, least = 0;
        for (int s = 0; s < u.HoldCount; s++)
        {
            int g = (int)u.GetCargoType(s);
            int value = g switch
            {
                (int)Goods.Muskets or (int)Goods.Tools => 0,
                (int)Goods.Horses => 1,
                _ => (sbyte)Session.Market.Bid(nation, g) << 4,
            };
            value *= u.CargoAmounts[s];
            if (slot < 0 || value < least) (slot, least) = (s, value);
        }
        var c = State.Colonies[colony];
        var goods = u.GetCargoType(slot);
        int amount = u.CargoAmounts[slot];
        int capacity = ColonyContext.Capacity(c);
        void Unload()
        {
            UnitCargo.Unload(u, slot, out _);
            c.Stock[(int)goods] = (short)(c.Stock[(int)goods] + amount);
        }
        if (goods != Goods.Food && c.Stock[(int)goods] + amount > capacity)
        {
            var v = _dialogs.Variables;
            v.SetString(0, c.Name).SetString(1, GoodsName((int)goods));
            v.SetNumber(0, c.Stock[(int)goods]).SetNumber(1, capacity).SetNumber(2, amount);
            _dialogs.Show(_stack, "WAREHOUSEFULL", r =>
            {
                if (r.Choice == 2) Unload();
            });
            return;
        }
        Unload();
    }

    /// <summary>OVERBOARD: "Nothing" or one of the holds is thrown into the sea.</summary>
    private void DumpOverboard(int unit)
    {
        var u = State.Units[unit];
        var popup = _dialogs.Create(new PopupRequest { Section = "OVERBOARD" });
        if (popup == null) return;
        PopupParser.AddChoice(popup, _labels.Misc[32], NothingChoice);
        for (int s = 0; s < u.HoldCount; s++)
            PopupParser.AddChoice(popup, $"{u.CargoAmounts[s]} {GoodsName((int)u.GetCargoType(s))}", s + 1);
        popup.Layout();
        _stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int choice = s.Result?.Choice ?? -1;
            if (choice >= 1 && choice <= u.HoldCount) UnitCargo.Unload(u, choice - 1, out _);
        });
    }

    private string GoodsName(int g) => g >= 0 && g < _rules.Cargo.Count ? _rules.Cargo[g].Name : "";

    /// <summary>A one-line message popup (the labels' texts).</summary>
    private void ShowText(string text, Action? done = null)
    {
        var popup = AdHoc(text);
        popup.Layout();
        _stack.Show(new PopupScene(popup, _dialogs.Renderer), _ => done?.Invoke());
    }

    private Popup AdHoc(string title) =>
        PopupParser.Parse(new TextFileSections($"@ADHOC\n@width=190\n{title}\n"), new PopupRequest { Section = "ADHOC" },
            _dialogs.Variables, _dialogs.Theme, _dialogs.Pictures)!;

    // ---- options ---------------------------------------------------------------------------------------------

    private static readonly int[] GameOptionBits = [0x8000, 0x4000, 0x1000, 0x800, 0x400, 0x200, 0x80];
    private static readonly int[] ColonyOptionBits = [2, 1, 0x80, 0x40, 0x20, 0x10, 8, 4, 0x100, 0x200];
    private static readonly int[] SoundOptionBits = [2, 4, 8];

    /// <summary>
    /// FUN_0001f7a0: GAMEOPTIONS (game flags 0x8000 … 0x80; the eighth box, the minimap, stays shown in this port
    /// because the map panel always draws it).
    /// </summary>
    private void GameOptions()
    {
        uint mask = 1u << GameOptionBits.Length;
        for (int i = 0; i < GameOptionBits.Length; i++)
            if ((H.GameFlags & GameOptionBits[i]) != 0) mask |= 1u << i;
        _dialogs.Checkbox(_stack, "GAMEOPTIONS", mask, r =>
        {
            if (r.Cancelled) return;
            int flags = H.GameFlags & 0x207F;
            for (int i = 0; i < GameOptionBits.Length; i++)
                if (r.IsChecked(i + 1)) flags |= GameOptionBits[i];
            H.GameFlags = (ushort)flags;
        });
    }

    /// <summary>COLONYOPTIONS: a report option is on when its bit of the colony-report flags is clear.</summary>
    private void ColonyOptions()
    {
        uint mask = 0;
        for (int i = 0; i < ColonyOptionBits.Length; i++)
            if ((H.Flags460 & ColonyOptionBits[i]) == 0) mask |= 1u << i;
        _dialogs.Checkbox(_stack, "COLONYOPTIONS", mask, r =>
        {
            if (r.Cancelled) return;
            int flags = H.Flags460;
            for (int i = 0; i < ColonyOptionBits.Length; i++)
                flags = r.IsChecked(i + 1) ? flags & ~ColonyOptionBits[i] : flags | ColonyOptionBits[i];
            H.Flags460 = (ushort)flags;
        });
    }

    /// <summary>SOUNDOPTIONS: background music, event music, sound effects.</summary>
    private void SoundOptions()
    {
        uint mask = 0;
        for (int i = 0; i < SoundOptionBits.Length; i++)
            if ((H.OptionFlags & SoundOptionBits[i]) != 0) mask |= 1u << i;
        _dialogs.Checkbox(_stack, "SOUNDOPTIONS", mask, r =>
        {
            if (r.Cancelled) return;
            int flags = H.OptionFlags;
            for (int i = 0; i < SoundOptionBits.Length; i++)
                flags = r.IsChecked(i + 1) ? flags | SoundOptionBits[i] : flags & ~SoundOptionBits[i];
            H.OptionFlags = (ushort)flags;
            if ((flags & 6) == 0) _stack.Audio.StopMusic();
        });
    }

    private static readonly int[] Tunes = [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x39, 0x38, 0x3B];

    /// <summary>PICKMUSIC and its sub-lists PICKINDEPENDENCE / PICKMILITARY / PICKINDIAN.</summary>
    private void PickMusic()
    {
        _dialogs.Show(_stack, "PICKMUSIC", r =>
        {
            switch (r.Choice)
            {
                case >= 1 and <= 10: Audio.Music.PlayTrack(Tunes[r.Choice - 1]); break;
                case 11:
                    _dialogs.Show(_stack, "PICKINDEPENDENCE", s =>
                    {
                        if (s.Choice is >= 1 and <= 3) Audio.Music.PlayTrack(s.Choice switch { 1 => 0x2A, 2 => 0x2C, _ => 0x2D });
                    });
                    break;
                case 12:
                    _dialogs.Show(_stack, "PICKMILITARY", s =>
                    {
                        if (s.Choice is >= 1 and <= 4) Audio.Music.PlayTrack(0x2D + s.Choice);
                    });
                    break;
                case 13:
                    _dialogs.Show(_stack, "PICKINDIAN", s =>
                    {
                        if (s.Choice is >= 1 and <= 4) Audio.Music.PlayTrack(0x31 + (s.Choice > 2 ? s.Choice + 1 : s.Choice));
                    });
                    break;
            }
        });
    }

    // ---- save / load / retire --------------------------------------------------------------------------------

    /// <summary>SAVEGAME: the eight save slots, then SAVEGOOD ("&lt;slot&gt; saved as COLONYn.SAV") or SAVEERROR.</summary>
    private void SaveGame()
    {
        if (Busy) return;
        string language = _dialogs.Theme.Language;
        var (lines, _) = LoadGameMenu.ReadSlots(_saveDirectory, _rules, _labels, _dialogs.Theme.Font, language);
        var popup = LoadGameMenu.CreatePopup(_dialogs, "SAVEGAME", lines.Take(SaveSlots.SaveSlotCount).ToList());
        if (popup == null) return;
        _stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int choice = s.Result?.Choice ?? 0;
            if (choice < 1 || choice > SaveSlots.SaveSlotCount) return;
            int slot = choice - 1;
            string section = "SAVEGOOD";
            try
            {
                Directory.CreateDirectory(_saveDirectory);
                Session.Save(slot);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                section = "SAVEERROR";
            }
            var (after, _) = LoadGameMenu.ReadSlots(_saveDirectory, _rules, _labels, _dialogs.Theme.Font, language);
            _dialogs.Variables.SetString(0, SaveSlots.FileName(slot, assignAvailable: false)).SetString(1, after[slot]);
            _dialogs.Show(_stack, section);
        });
    }

    /// <summary>LOADGAME: the slot list; a loaded game replaces this one.</summary>
    private void LoadGame()
    {
        if (Busy) return;
        LoadGameMenu.Show(_stack, _dialogs, _rules, _labels, _saveDirectory, (outcome, state) =>
        {
            if (outcome == LoadGameMenu.Outcome.Loaded && state != null) Loaded?.Invoke(state);
        });
    }

    /// <summary>Retire (after RETIRE "Yes"): the final score and Hall of Fame unless scoring is over, then the end.</summary>
    private void Retire()
    {
        // FUN_0003edea: the final scoring ends with the Hall of Fame; when the end check already scored the game
        // (flag 0x10) the table holds the entry, so only the Hall of Fame is left to show.
        if ((H.GameFlags & 0x10) != 0)
        {
            var context = ReportContext();
            context.Politics.HallOfFame = Session.Politics.HallOfFame;
            _stack.Show(ReportScenes.HallOfFame(context), _ => Exited?.Invoke());
        }
        else ReportScenes.ShowFinalScore(_stack, ReportContext(), () => Exited?.Invoke());
    }

    /// <summary>The game ended (victory, defeat or the last year): the final score, then the end.</summary>
    private void GameOver() => Retire();

    private TradeRouteEditor TradeRoutes() => new(this, _stack, _dialogs, _labels, _rules);
}
