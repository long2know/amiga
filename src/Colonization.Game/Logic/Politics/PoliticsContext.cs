using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Politics;

/// <summary>
/// A string slot filled from a GameENG.txt list section (for example @COUNTRIES or @ORDINAL) by FUN_000105d4.
/// The UI resolves <see cref="List"/>[<see cref="Index"/>] into STRING<see cref="Slot"/>.
/// </summary>
public sealed record TextListRef(int Slot, string List, int Index);

/// <summary>
/// One message box or question raised by the politics code. <see cref="Key"/> is the GameENG.txt section name;
/// STRINGn / NUMBERn placeholders are in <see cref="Strings"/> / <see cref="Numbers"/> (the original fills them with
/// FUN_0001a50c / FUN_0001a59e before calling the popup).
/// </summary>
public sealed class PoliticsEvent
{
    public PoliticsEvent(string key, int nation)
    {
        Key = key;
        Nation = nation;
    }

    /// <summary>GameENG.txt section key (e.g. "KINGTAX", "TEAPARTY", "SUCCESSION").</summary>
    public string Key { get; }

    /// <summary>Nation the message concerns (-1 when global).</summary>
    public int Nation { get; }

    /// <summary>%STRING0..%STRING4.</summary>
    public string?[] Strings { get; } = new string?[5];

    /// <summary>%NUMBER0..%NUMBER3.</summary>
    public int[] Numbers { get; } = new int[4];

    /// <summary>String slots taken from a list section instead of literal text.</summary>
    public List<TextListRef> ListStrings { get; } = [];

    /// <summary>
    /// When set, the options are not the section's own trailing lines but those of this section
    /// (FUN_00070a34 shows the tax text with the @TAXOPTIONS choices).
    /// </summary>
    public string? OptionsKey { get; set; }

    /// <summary>Explicit menu options (WHICHFREEDOM lists the candidate fathers). Answers are 1-based indexes.</summary>
    public List<string> Options { get; } = [];

    /// <summary>Extra identifiers for the UI (father index, colony index, goods index…), keyed by name.</summary>
    public Dictionary<string, int> Data { get; } = [];

    public PoliticsEvent S(int slot, string? text)
    {
        Strings[slot] = text;
        return this;
    }

    public PoliticsEvent N(int slot, int value)
    {
        Numbers[slot] = value;
        return this;
    }

    public PoliticsEvent L(int slot, string list, int index)
    {
        ListStrings.Add(new TextListRef(slot, list, index));
        return this;
    }

    public PoliticsEvent D(string name, int value)
    {
        Data[name] = value;
        return this;
    }

    public override string ToString() => Key;
}

/// <summary>Presentation of politics messages (FUN_0001d098 / FUN_0001d0f2 / FUN_0001d106 / menus).</summary>
public interface IPoliticsUi
{
    /// <summary>Informational message (no choice).</summary>
    void Show(PoliticsEvent e);

    /// <summary>Question; returns the 1-based option index exactly like the original popup routines.</summary>
    int Ask(PoliticsEvent e);
}

/// <summary>
/// Operations owned by other modules that the politics code calls. <see cref="DefaultPoliticsHost"/> implements
/// them with the shared Natives code; the game shell may substitute its own.
/// </summary>
public interface IPoliticsHost
{
    /// <summary>FUN_0005b4ae(tribe, nation, delta, 0): changes a tribe's tension toward a nation.</summary>
    void ChangeTension(PoliticsContext ctx, int tribe, int nation, int delta);

    /// <summary>
    /// FUN_00027d44: recomputes the per-nation report counters (0x806A4.., 0x806D4..) after units or colonies
    /// changed hands. The counters are owned by the turn/report code.
    /// </summary>
    void RecomputeNationStats(PoliticsContext ctx, int nation);

    /// <summary>Tick value for FUN_00040402 (srand from the 0x79e20 timer).</summary>
    long Ticks();
}

/// <summary>
/// Default host: tension through <see cref="NativeAlarm.AddTension"/>; report counters are left as they are
/// (the per-turn report pass of the shell refreshes them); ticks from the environment.
/// </summary>
public class DefaultPoliticsHost : IPoliticsHost
{
    public virtual void ChangeTension(PoliticsContext ctx, int tribe, int nation, int delta) =>
        NativeAlarm.AddTension(ctx.Natives, tribe, nation, delta);

    public virtual void RecomputeNationStats(PoliticsContext ctx, int nation) { }

    public virtual long Ticks() => Environment.TickCount64;
}

/// <summary>Everything the politics routines read or write.</summary>
public sealed class PoliticsContext
{
    public PoliticsContext(GameState game, GameRules rules, GameRandom random, IPoliticsUi ui,
        IPoliticsHost? host = null, GameLabels? labels = null, WorldMap? map = null)
    {
        Game = game;
        Rules = rules;
        Random = random;
        Ui = ui;
        Labels = labels;
        Map = map ?? WorldMap.FromGame(game);
        Host = host ?? new DefaultPoliticsHost();
        Stacks = new UnitStacks(game, Map);
        Market = new EuropeMarket(game, rules, random);
        Tax = new EuropeTax(Market, random);
        Natives = NativeContext.FromRules(game, Map, rules, random, Host.Ticks);
    }

    public GameState Game { get; }
    public GameRules Rules { get; }
    public GameRandom Random { get; }
    public IPoliticsUi Ui { get; }
    public IPoliticsHost Host { get; }
    public WorldMap Map { get; }
    public GameLabels? Labels { get; }
    public UnitStacks Stacks { get; }
    public EuropeMarket Market { get; }
    public EuropeTax Tax { get; }
    public NativeContext Natives { get; }

    /// <summary>
    /// 0x81E74..0x81E7A: mercenary force offered (regulars, dragoons, -, artillery in
    /// <see cref="IndependenceLogic.UnitForForceKind"/> kind order 0..3). Not saved by the original.
    /// </summary>
    public short[] Mercenaries { get; } = new short[4];

    /// <summary>
    /// 0x77D50: set by the end check after independence is won; the main loop FUN_00038e1e then runs the
    /// final scoring (<see cref="EndGameLogic.RunPendingScoring"/>). Not saved.
    /// </summary>
    public bool ScoringPending { get; set; }

    /// <summary>
    /// Contents of HallFame.dat, read and written by FUN_0003edea. The shell loads/saves the file
    /// (<see cref="Logic.NewGame.HallOfFame.Load"/>, <see cref="Logic.NewGame.HallOfFame.Save"/>).
    /// </summary>
    public Logic.NewGame.HallOfFame HallOfFame { get; set; } = new();

    /// <summary>
    /// Where HallFame.dat lives; when set, <see cref="ScoreLogic.FinalScore"/> reads the table before entering
    /// the result and writes it back, as FUN_0003edea does. Null keeps the table in memory only.
    /// </summary>
    public string? HallOfFameDirectory { get; set; }

    public GameHeader Header => Game.Header;

    public bool Declared => (Header.GameFlags & GameFlagBits.Declared) != 0;

    public int Difficulty => (int)Header.Difficulty;

    public int HumanNation => Header.HumanNation;

    /// <summary>0x7A4AE: nation that became the Royal Expeditionary Force after succession, or -1.</summary>
    public int RefNation
    {
        get => Header.Words4AE[0];
        set => Header.Words4AE[0] = (short)value;
    }

    /// <summary>0x7A4B0: nation sending the intervention force, or -1.</summary>
    public int InterventionNation
    {
        get => Header.Words4AE[1];
        set => Header.Words4AE[1] = (short)value;
    }

    /// <summary>0x7A4B2: nation supplying mercenaries, or -1.</summary>
    public int MercenaryNation
    {
        get => Header.Words4AE[2];
        set => Header.Words4AE[2] = (short)value;
    }

    public void SetFlag(int bits) => Header.GameFlags |= (ushort)bits;

    public void ClearFlag(int bits) => Header.GameFlags &= (ushort)~bits;

    public bool HasFlag(int bits) => (Header.GameFlags & bits) != 0;

    /// <summary>The "is human" test used everywhere: n &lt; 4 and player control byte 0x7A51B+n*0x34 == 0.</summary>
    public bool IsHuman(int n) => n is >= 0 and < 4 && Game.Players[n].Control == PlayerControl.Human;

    public NationState Nation(int n) => Game.Nations[n];

    /// <summary>hunk75_start(nation, father).</summary>
    public bool HasFather(int n, FoundingFather f) => n is >= 0 and < 4 && Game.Nations[n].HasFather(f);

    public static int Owner(Unit u) => u.NationByte & 0x0F;

    public static bool IsShip(UnitType t) => t is >= UnitType.Caravel and <= UnitType.ManOWar;

    public UnitTypeInfo UnitRule(UnitType t) => Rules.Units[(int)t];

    /// <summary>Report byte 0x806AC + k*4 + n (k = 2 → 0x806B4, 5 → 0x806C0).</summary>
    public int Report(int k, int n) => Game.Reports.PerNation806AC[k][n];

    /// <summary>Report byte 0x806D8 + offset + n*19 (0x10 → 0x806E8, 0x11 → 0x806E9, 0x12 → 0x806EA).</summary>
    public int Report806D8(int offset, int n) => Game.Reports.Data806D8[offset + n * 19];

    /// <summary>FUN_00021106: owner of the unit stack on a tile, -1 when there is none.</summary>
    public int UnitOwnerAt(int x, int y)
    {
        int top = Stacks.Top(x, y);
        return top < 0 ? -1 : Owner(Game.Units[top]);
    }

    /// <summary>FUN_000211d6: owner of the colony or settlement on a tile, -1 when there is none.</summary>
    public int TownOwnerAt(int x, int y)
    {
        int c = ColonyAt(x, y);
        if (c >= 0) return (int)Game.Colonies[c].Owner;
        foreach (var s in Game.Settlements)
            if (s.X == x && s.Y == y) return (int)s.Owner;
        return -1;
    }

    /// <summary>FUN_0004dbe0: colony on a tile or -1.</summary>
    public int ColonyAt(int x, int y) => Stacks.ColonyAt(x, y);

    /// <summary>FUN_000250e4: uses up all of the unit's moves (Magellan adds a move to ships).</summary>
    public void EndMoves(int unit)
    {
        var u = Game.Units[unit];
        int m = (byte)UnitRule(u.Type).MovesThirds;
        if (IsShip(u.Type) && HasFather(Owner(u), FoundingFather.FerdinandMagellan)) m += 3;
        u.Byte05 = (byte)m;
    }

    /// <summary>FUN_00024364(unit, n): the unit has been seen by nation n.</summary>
    public void MarkSeen(int unit, int nation) => Game.Units[unit].NationByte |= (byte)(0x10 << nation);

    /// <summary>Player country/colony name (player record +0x18, e.g. "New England").</summary>
    public string CountryName(int n) => n is >= 0 and < 4 ? Game.Players[n].CountryName : "";

    /// <summary>Player leader name (player record +0).</summary>
    public string LeaderName(int n) => n is >= 0 and < 4 ? Game.Players[n].LeaderName : "";

    /// <summary>
    /// FUN_0003d980(n, slot): @COUNTRY name of a European nation (0x8055c); the Dutch get "The " (lower-cased to
    /// "the " unless it starts the sentence, i.e. unless written to STRING0).
    /// </summary>
    public string NationCountry(int n, int slot = 1)
    {
        if (n is < 0 or >= 4) return n >= 4 && n - 4 < Rules.Tribes.Count ? Rules.Tribes[n - 4].Name : "";
        string c = Rules.Nations[n].Country;
        if (n != 3) return c;
        return (slot == 0 ? "The " : "the ") + c;
    }

    /// <summary>
    /// FUN_0003da50: adjective of a nation. After the declaration the human player's is "Rebel" (Misc[69],
    /// 0x80A3E) and the REF's "Tory" (Misc[70]); tribes use @TRIBES +2.
    /// </summary>
    public string NationAdjective(int n)
    {
        if (n >= 4) return n - 4 < Rules.Tribes.Count ? Rules.Tribes[n - 4].Adjective : "";
        if (n < 0) return "";
        if (Declared && Labels != null)
        {
            if (n == HumanNation) return Labels.Misc[69];
            if (n == RefNation) return Labels.Misc[70];
        }
        return Rules.Nations[n].Nationality;
    }

    /// <summary>FUN_0003d9ee: plural people name; "Rebels" (Misc[86]) / "Tories" (Misc[87]) after the declaration.</summary>
    public string NationPlural(int n)
    {
        if (n >= 4) return n - 4 < Rules.Tribes.Count ? Rules.Tribes[n - 4].Name : "";
        if (n < 0) return "";
        if (Declared && Labels != null)
        {
            if (n == HumanNation) return Labels.Misc[86];
            if (n == RefNation) return Labels.Misc[87];
        }
        return Rules.Nations[n].Nationality;
    }

    /// <summary>0x805C8[difficulty]: the King's form of address for the player ("Viceroy" ...).</summary>
    public string DifficultyTitle => Difficulty < Rules.Difficulties.Count ? Rules.Difficulties[Difficulty] : "";

    /// <summary>
    /// FUN_00070a34: tax change through <see cref="EuropeTax.ChangeTax"/>. For a human raise the question is
    /// <paramref name="e"/> with the @TAXOPTIONS answers (1 = kiss the ring, 2 = hold a party); a refusal is
    /// followed by the TEAPARTY message.
    /// </summary>
    public EuropeTax.TaxChangeResult ChangeTax(int nation, int delta, PoliticsEvent? e)
    {
        bool asked = false;
        var r = Tax.ChangeTax(nation, delta, e == null ? null : offer =>
        {
            asked = true;
            string goods = Rules.Cargo[offer.Goods].Name, colony = Game.Colonies[offer.Colony].Name;
            e.N(0, Math.Abs(offer.NewRate - offer.OldRate)).N(1, offer.NewRate).S(3, colony + " " + goods)
                .D("goods", offer.Goods).D("colony", offer.Colony);
            e.OptionsKey = "TAXOPTIONS";
            return Ask(e) != 2;
        });
        if (e != null && !asked && r.Delta != 0 && IsHuman(nation))
        {
            // 0x70c20..0x70c4e: NUMBER0 = |delta|, NUMBER1 = new rate; no goods to refuse → plain message.
            Show(e.N(0, Math.Abs(r.Delta)).N(1, r.NewRate));
        }
        if (r.Refused)
        {
            // 0x70dcc..0x70e28: NUMBER0 amount, STRING0 goods, STRING1 colony, STRING2 home port, STRING3 the
            // "<colony> <goods>" party name built at 0x70cc8 before the question.
            string goods = Rules.Cargo[r.Goods].Name, colony = Game.Colonies[r.Colony].Name;
            Show(new PoliticsEvent("TEAPARTY", nation)
                .S(0, goods).S(1, colony).S(2, Rules.Nations[nation].HomePort).S(3, colony + " " + goods)
                .N(0, r.PartyAmount).D("goods", r.Goods).D("colony", r.Colony));
        }
        return r;
    }

    public void Show(PoliticsEvent e) => Ui.Show(e);

    public int Ask(PoliticsEvent e) => Ui.Ask(e);
}

/// <summary>Bits of the game flags byte 0x7A45F (low byte of <see cref="GameHeader.GameFlags"/>).</summary>
public static class GameFlagBits
{
    /// <summary>Independence declared.</summary>
    public const int Declared = 0x01;
    /// <summary>Intervention force has been announced (FUN_0003b57e).</summary>
    public const int InterventionArrived = 0x02;
    /// <summary>AMBUSHHINT/CONSIDER shown once after the declaration.</summary>
    public const int InterventionHinted = 0x04;
    /// <summary>War of independence won.</summary>
    public const int Won = 0x08;
    /// <summary>Score has been finalised (Hall of Fame written).</summary>
    public const int Scored = 0x10;
    /// <summary>Debug/cheat flag that forces the victory check to succeed.</summary>
    public const int ForceWin = 0x20;
    /// <summary>Raises the remaining-REF-units threshold of the victory check from 1 to 8.</summary>
    public const int Bit40 = 0x40;
}

/// <summary>European relation byte bits (nation +0x34+other, tribe +0x36+4+other).</summary>
public static class RelationBits
{
    /// <summary>Contact made; with <see cref="Peace"/> clear this means war.</summary>
    public const int Contact = 0x20;
    public const int Peace = 0x40;
    /// <summary>Set by KINGNEWWAR (FUN_000727c0) when the King drags the colonies into a European war.</summary>
    public const int KingsWar = 0x10;

    /// <summary>War test used by FUN_000727c0: (rel &amp; 0x60) == 0x20.</summary>
    public static bool IsWar(int rel) => (rel & 0x60) == Contact;
}
