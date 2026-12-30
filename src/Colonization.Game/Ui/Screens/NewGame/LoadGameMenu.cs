using Colonization.Game.Engine;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.NewGame;

/// <summary>
/// hunk33 FUN_00027444 ("Load game") with its slot list FUN_00026fd6: the LOADGAME popup gets one line per
/// slot 0..9 (FUN_0001aa38) describing the saved game (FUN_00032966 header read), or "(EMPTY)" ("(vide)" in
/// French, DAT_000771d0 / DAT_000771c8). Choosing a filled slot loads it (FUN_00032b02) and reports the
/// outcome with LOADGOOD / LOADERROR / LOADNOT / LOADOLD / LOADSIZE, %STRING0 = the file name.
/// </summary>
public static class LoadGameMenu
{
    /// <summary>Maximum leader-name width in the list (0x65 pixels, FUN_0001489a).</summary>
    public const int MaxLeaderWidth = 0x65;
    /// <summary>Misc[19] (0x80a00): "of the".</summary>
    public const int OfTheMisc = 19;

    /// <summary>Outcome of the load screen.</summary>
    public enum Outcome
    {
        /// <summary>FUN_00027444 returned 0: the game was loaded.</summary>
        Loaded,
        /// <summary>Returned 1: cancelled, empty slot, or a rejected file (back to the caller).</summary>
        Cancelled,
        /// <summary>Returned 2: the loader failed after it had started overwriting the game (the original exits).</summary>
        Failed,
    }

    /// <summary>Empty-slot text (DAT_000771c8 "(vide)" when DAT_0007333a == 2 (French), else DAT_000771d0 "(EMPTY)").</summary>
    public static string EmptySlot(string language) => language == "FRE" ? "(vide)" : "(EMPTY)";

    /// <summary>
    /// FUN_00026fd6 0x27080..0x2716a: "Explorer Peter Minuit of the Dutch, Spring 1540". The leader name is cut
    /// one character at a time until it is narrower than 0x65 pixels in the popup font.
    /// </summary>
    public static string SlotLine(SaveSlotInfo info, GameRules rules, GameLabels labels, BitmapFont font, string language)
    {
        string leader = info.LeaderName;
        while (leader.Length > 0 && font.Measure(leader) >= MaxLeaderWidth) leader = leader[..^1];
        int d = (int)info.Difficulty, n = (int)info.Nation, s = (int)info.Season;
        string difficulty = d >= 0 && d < rules.Difficulties.Count ? rules.Difficulties[d] : "";
        string season = s >= 0 && s < rules.Seasons.Count ? rules.Seasons[s] : "";
        // 0x2716e: English (DAT_0007333a == 1) reads @NATIONALITY (0x80564), the others @NATIONABBREV (0x8056c).
        string nationality = n < 0 || n >= rules.Nations.Count ? ""
            : language == "ENG" ? rules.Nations[n].Nationality : rules.Nations[n].Abbreviation;
        string ofThe = OfTheMisc < labels.Misc.Count ? labels.Misc[OfTheMisc] : "of the";
        return $"{difficulty} {leader} {ofThe} {nationality}, {season} {info.Year}";
    }

    /// <summary>The ten slot lines and which slots hold a readable game (DAT_000810d0).</summary>
    public static (string[] Lines, bool[] Filled) ReadSlots(string saveDirectory, GameRules rules, GameLabels labels,
        BitmapFont font, string language)
    {
        var lines = new string[SaveSlots.LoadSlotCount];
        var filled = new bool[SaveSlots.LoadSlotCount];
        for (int slot = 0; slot < lines.Length; slot++)
        {
            lines[slot] = EmptySlot(language);
            string path = SaveSlots.HostPath(saveDirectory, slot);
            if (!File.Exists(path)) continue;
            try
            {
                var info = SaveGame.ReadSlotInfo(File.ReadAllBytes(path));
                lines[slot] = SlotLine(info, rules, labels, font, language);
                filled[slot] = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return (lines, filled);
    }

    /// <summary>The LOADGAME popup with the slot list (FUN_00026fd6), not yet shown.</summary>
    public static Popup? CreatePopup(Dialogs dialogs, string section, IReadOnlyList<string> lines)
    {
        var popup = dialogs.Create(new PopupRequest { Section = section });
        if (popup == null) return null;
        popup.Flags = (popup.Flags & ~PopupFlags.ClickCloses) | PopupFlags.ClickAnywhere;
        for (int i = 0; i < lines.Count; i++) PopupParser.AddChoice(popup, lines[i], i + 1);
        popup.Layout();
        return popup;
    }

    /// <summary>
    /// FUN_00027444: shows the list, loads the chosen slot and reports the result. <paramref name="done"/> gets
    /// the outcome and, when loaded, the game.
    /// </summary>
    public static void Show(SceneStack stack, Dialogs dialogs, GameRules rules, GameLabels labels, string saveDirectory,
        Action<Outcome, GameState?> done)
    {
        string language = dialogs.Theme.Language;
        var (lines, filled) = ReadSlots(saveDirectory, rules, labels, dialogs.Theme.Font, language);
        var popup = CreatePopup(dialogs, "LOADGAME", lines);
        if (popup == null)
        {
            done(Outcome.Cancelled, null);
            return;
        }
        stack.Show(new PopupScene(popup, dialogs.Renderer), scene =>
        {
            int choice = scene.Result?.Choice ?? 0;
            if (choice < 1 || choice > filled.Length || !filled[choice - 1])
            {
                done(Outcome.Cancelled, null);
                return;
            }
            int slot = choice - 1;
            var (result, state) = Load(saveDirectory, slot);
            dialogs.Variables.SetString(0, SaveSlots.FileName(slot, assignAvailable: false));
            dialogs.Show(stack, ResultSection(result), _ =>
                done(result switch
                {
                    SaveLoadResult.Ok => Outcome.Loaded,
                    SaveLoadResult.Error => Outcome.Failed,
                    _ => Outcome.Cancelled,
                }, state));
        });
    }

    /// <summary>FUN_00032b02 on the slot's file.</summary>
    public static (SaveLoadResult Result, GameState? State) Load(string saveDirectory, int slot)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(SaveSlots.HostPath(saveDirectory, slot));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (SaveLoadResult.Error, null);
        }
        var r = SaveGame.TryRead(data, out var state);
        return (r, r == SaveLoadResult.Ok ? state : null);
    }

    /// <summary>The 0x27494 switch: 0 LOADGOOD, 2 LOADNOT, 3 LOADOLD, 4 LOADSIZE, anything else LOADERROR (returns 2).</summary>
    public static string ResultSection(SaveLoadResult r) => r switch
    {
        SaveLoadResult.Ok => "LOADGOOD",
        SaveLoadResult.NotASave => "LOADNOT",
        SaveLoadResult.OldVersion => "LOADOLD",
        SaveLoadResult.MapSizeMismatch => "LOADSIZE",
        _ => "LOADERROR",
    };
}
