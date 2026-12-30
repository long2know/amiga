using System.Text;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Rules;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.NewGame;

/// <summary>
/// hunk77 FUN_0003edea: the Hall of Fame. hunk77_start (0x3ddf0) copies the woodtile background over the
/// whole screen (FUN_0001503e) and opens an untitled window (FUN_0001891e, 0x138×0xaa at (0, 0x14)) whose
/// frame is then covered by the full-screen blit FUN_000144fc; the text goes straight to the screen
/// bitmap in fontintr (FUN_00025576 / FUN_00025602). Any key (code ≤ 0xff) or click closes it.
/// The table is read from and written back to HallFame.dat (<see cref="HallOfFame"/>).
/// </summary>
public sealed class HallOfFameScene : Scene
{
    /// <summary>Misc[] indexes (table 0x809b4): title 0x80b34, "Free" 0x80b32, "to" 0x80b36, "A.D." 0x80b38,
    /// "President" 0x80b3a, "General, Continental Army" 0x80b3c, "Leader" 0x80b3e, "Score" 0x80b40,
    /// "Colonization Rating" 0x80b42, "of the" 0x809da, "Colonies" 0x80a72.</summary>
    public const int OfTheMisc = 19, ColoniesMisc = 95, FreeMisc = 191, TitleMisc = 192, ToMisc = 193, AdMisc = 194,
        PresidentMisc = 195, GeneralMisc = 196, LeaderMisc = 197, ScoreMisc = 198, RatingMisc = 199;

    private static readonly ContextAction[] Actions = [new("Continue", GameKeys.Enter)];

    private readonly UiTheme _theme;
    private readonly PopupRenderer _renderer;
    private readonly GameRules _rules;
    private readonly GameLabels _labels;
    private readonly Palette? _palette;

    /// <param name="newEntry">The entry to insert (FUN_0003edea's argument; null from the menu).</param>
    /// <param name="palette">Palette left on screen by the caller (the original does not set one).</param>
    public HallOfFameScene(UiTheme theme, GameRules rules, GameLabels labels, string saveDirectory,
        HallOfFameEntry? newEntry = null, Palette? palette = null)
        : this(theme, rules, labels, LoadAndInsert(saveDirectory, newEntry), saveDirectory, palette)
    {
    }

    /// <summary>Shows a table already read (and possibly updated, e.g. by ScoreLogic.FinalScore), writing it
    /// back to <paramref name="saveDirectory"/> when given.</summary>
    public HallOfFameScene(UiTheme theme, GameRules rules, GameLabels labels, HallOfFame table, string? saveDirectory,
        Palette? palette = null)
    {
        _theme = theme;
        _renderer = new PopupRenderer(theme);
        _rules = rules;
        _labels = labels;
        _palette = palette;
        Table = table;
        // DEVIATION: the original only waits for input when the write succeeds (0x3f3b0); the port always
        // shows the table so it is visible on read-only hosts too.
        Saved = saveDirectory != null && Table.Save(saveDirectory);
    }

    private static HallOfFame LoadAndInsert(string saveDirectory, HallOfFameEntry? entry)
    {
        var t = HallOfFame.Load(saveDirectory);
        if (entry != null) t.Insert(entry);
        return t;
    }

    public HallOfFame Table { get; }

    /// <summary>Whether HallFame.dat could be written back.</summary>
    public bool Saved { get; }

    public override bool IsOpaque => true;
    public override Palette? Palette => _palette;
    public override IReadOnlyList<ContextAction> ContextActions => Actions;

    public override void Update(InputState input, TimeSpan dt)
    {
        // 0x3f3ec: a click (DAT_00074536) or a key code ≤ 0xff.
        while (input.TryReadKey(out int key))
            if (key <= 0xff) { Finish(); return; }
        if (input.WasPressed(MouseButtons.Left)) Finish();
    }

    public override void Render(Surface s)
    {
        _renderer.FillBackground(s, 0, 0, Surface.ScreenWidth, Surface.ScreenHeight, UiPens.WoodBackground);
        var font = _theme.Font;
        var pens = _theme.Pens;
        DrawCentred(s, Misc(TitleMisc), 3, pens.Text);
        int y = 0x10;
        for (int i = 0; i < HallOfFame.Count; i++)
        {
            // 0x3ef3c: the 5th row shows number 6 (highlighted) when the new entry fell to the sentinel slot.
            int shown = i == 4 && Table.Inserted == 5 ? 5 : i;
            var e = Table.Entries[i];
            if (e.IsEmpty) continue;
            int pen = Table.Inserted == shown ? pens.Highlight : pens.Text;
            y += 5;
            var (line1, x1) = Line1(shown, e);
            _renderer.DrawText(s, font, line1, x1, y, pen);
            int y2 = y + font.Height + 1;
            _renderer.DrawText(s, font, Line2(e), 0x19, y2, pen);
            y2 += font.Height + 1;
            DrawCentred(s, Line3(e), y2, pen);
            y = y2 + font.Height;
        }
    }

    private string Language => _theme.Language;

    private string Misc(int i) => i < _labels.Misc.Count ? _labels.Misc[i] : "";

    /// <summary>FUN_0003daf0 for a European nation: the abbreviation in German, else the nationality.</summary>
    private string Nationality(int nation)
    {
        if (nation < 0 || nation >= _rules.Nations.Count) return "";
        var n = _rules.Nations[nation];
        return Language == "GER" ? n.Abbreviation : n.Nationality;
    }

    /// <summary>0x3ef6c..0x3f0da: number, difficulty (ENG), name, "of the", [nationality (FRE)], ["Free"],
    /// then the nationality at x 10 (ENG) or " Score: n" at x 2 (others).</summary>
    public (string Text, int X) Line1(int number, HallOfFameEntry e)
    {
        var b = new StringBuilder();
        b.Append(number + 1).Append(".  ");
        if (Language == "ENG")
        {
            int d = e.Difficulty;
            b.Append(d >= 0 && d < _rules.Difficulties.Count ? _rules.Difficulties[d] : "").Append(' ');
        }
        b.Append(e.Name).Append(' ').Append(Misc(OfTheMisc)).Append(' ');
        if (Language == "FRE") b.Append(Nationality(e.Nation)).Append(' ');
        if (e.Free != 0) b.Append(Misc(FreeMisc)).Append(' ');
        if (Language == "ENG") return (b.Append(Nationality(e.Nation)).ToString(), 10);
        b.Append(' ').Append(Misc(ScoreMisc)).Append(": ").Append(e.Score);
        return (b.ToString(), 2);
    }

    /// <summary>0x3f0ec..0x3f2cc: title held, then the year (and score, except in German); drawn at x 0x19.</summary>
    public string Line2(HallOfFameEntry e)
    {
        var b = new StringBuilder();
        if (e.President != 0)
        {
            string name = e.Nation >= 0 && e.Nation < _rules.Nations.Count ? _rules.Nations[e.Nation].IndependentName : "";
            b.Append(Misc(PresidentMisc)).Append(", ").Append(name);
        }
        else if (e.Free != 0)
            b.Append(Misc(GeneralMisc));
        else
        {
            b.Append(Misc(LeaderMisc)).Append(", ");
            if (Language == "FRE") b.Append(Misc(ColoniesMisc)).Append(' ').Append(Nationality(e.Nation));
            else b.Append(Nationality(e.Nation)).Append(' ').Append(Misc(ColoniesMisc));
        }
        b.Append(' ');
        if (Language == "FRE")
            return b.Append("en").Append(' ').Append(Misc(AdMisc)).ToString();
        b.Append(Misc(ToMisc)).Append(' ').Append(Misc(AdMisc)).Append(' ').Append(e.Year);
        if (Language != "GER") b.Append(".  ").Append(Misc(ScoreMisc)).Append(": ").Append(e.Score);
        return b.ToString();
    }

    /// <summary>0x3f2de..0x3f34c: "--- Colonization Rating: n% ---", centred.</summary>
    public string Line3(HallOfFameEntry e) => $"--- {Misc(RatingMisc)}: {e.Rating}% ---";

    /// <summary>FUN_00025602(text, 0, 0x140, y): centred between x 0 and 320.</summary>
    private void DrawCentred(Surface s, string text, int y, int pen) =>
        _renderer.DrawText(s, _theme.Font, text, (Surface.ScreenWidth - _theme.Font.Measure(text)) / 2, y, pen);
}
