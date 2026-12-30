using Colonization.Formats.Text;
using Colonization.Game.Logic.Combat;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Politics;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.Reports;
using Colonization.Game.Ui.Screens.Woodcuts;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>How the logic's messages and questions are shown (the popups of Game{LANG}.txt and their cues).</summary>
public sealed partial class GameController
{
    /// <summary>Name length of the text entries (FUN_0001d172 callers: 0x17).</summary>
    public const int NameLength = 23;

    private Dialogs? _debugDialogs;

    /// <summary>Shows <paramref name="messages"/> one after the other, then calls <paramref name="done"/>.</summary>
    public void Present(IReadOnlyList<GameMessage> messages, Action done)
    {
        int i = 0;
        Next();

        void Next()
        {
            while (i < messages.Count)
            {
                var m = messages[i++];
                if (_disposed) return;
                if (_decisions.WasAnswered(m)) continue;
                bool sync = true, finished = false;
                Show(m, () =>
                {
                    finished = true;
                    if (!sync) Next();
                });
                sync = false;
                if (!finished) return;
            }
            done();
        }
    }

    /// <summary>A question of the suspended logic: the popup's 1-based answer (0 when cancelled).</summary>
    public void Ask(GameMessage m, Action<int> answered) => Cue(m, () => Popup(m, true, answered));

    /// <summary>A text entry of the suspended logic (name of a colony, of the new land…).</summary>
    public void Enter(GameMessage m, string proposed, Action<string> entered) => Cue(m, () =>
    {
        SetVariables(m);
        var r = new PopupRequest { Section = m.Key ?? "", TextInput = true, DefaultText = proposed, MaxLength = NameLength };
        if (_dialogs.Create(r) == null)
        {
            entered(proposed);
            return;
        }
        _dialogs.Show(_stack, r, res => entered(res.Cancelled ? "" : res.Text ?? proposed));
    });

    /// <summary>A posted message (information, sound, screen switch).</summary>
    private void Show(GameMessage m, Action done)
    {
        switch (m.Kind)
        {
            case GameMessageKind.Autosave:
                done();
                return;
            case GameMessageKind.Sound when m.Payload is CombatCue cue:
                PlayCue(cue, done);
                return;
            case GameMessageKind.Move when m.Payload is CombatPresentation move && ReferenceEquals(_stack.Top, Map):
                Map.PlayMove(move, m.Unit, done);
                return;
            case GameMessageKind.Move:
                done();
                return;
            case GameMessageKind.Sound:
                Audio.Play(m);
                done();
                return;
            case GameMessageKind.Screen:
                if (m.Screen == GameScreen.Europe) OpenEurope(-1, done);
                else if (m.Screen == GameScreen.Colony && m.Colony >= 0 && Equals(m.Payload, GameSession.ZoomToColony))
                    OpenColonyScreen(m.Colony, done, panel: m.Numbers[0]);
                else if (m.Screen == GameScreen.Colony && m.Colony >= 0 && Equals(m.Payload, SessionServices.InfiltratedColony))
                    OpenColonyScreen(m.Colony, done, readOnly: true);
                else if (m.Screen == GameScreen.Colony && m.Colony >= 0)
                {
                    // FUN_00060f62 after a colony is founded: the colony sound, "Building a Colony" the first
                    // time (flag 2 was set by the logic) and the colony screen.
                    Audio.Sfx(Screens.Map.MapScene.SfxColony);
                    bool first = State.Colonies.Count(c => (int)c.Owner == m.Nation) == 1;
                    if (first)
                        WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, WoodcutKind.BuildingAColony, Audio.Music,
                            () => OpenColonyScreen(m.Colony, done), alreadyClaimed: true);
                    else OpenColonyScreen(m.Colony, done);
                }
                else done();
                return;
            case GameMessageKind.Colony when m.Key == null:
                done();
                return;
        }
        if (m.Key == null)
        {
            switch (m.Payload as string)
            {
                case "Hint":
                    Audio.Sfx(m.Numbers[0]);
                    break;
                case "PacificSighted":
                    WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, WoodcutKind.DiscoveryOfThePacificOcean,
                        Audio.Music, done, alreadyClaimed: true);
                    return;
            }
            done();
            return;
        }
        if (m.Payload as string == "Debug")
        {
            var d = DebugDialogs();
            if (d == null) done();
            else d.Show(_stack, m.Key, _ => done());
            return;
        }
        if (m.Key == "LANDHO")
        {
            // FUN_0003f4fe(1) then the LANDHO name entry: the new land is named after the player's choice.
            WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, WoodcutKind.DiscoveryOfTheNewWorld, Audio.Music, () =>
            {
                SetVariables(m);
                int n = m.Nation is >= 0 and < 4 ? m.Nation : Player;
                string current = State.Players[n].CountryName;
                _dialogs.Show(_stack, new PopupRequest
                {
                    Section = "LANDHO", TextInput = true, MaxLength = NameLength,
                    DefaultText = string.IsNullOrWhiteSpace(current) ? null : current,
                }, r =>
                {
                    if (!r.Cancelled && !string.IsNullOrWhiteSpace(r.Text)) State.Players[n].CountryName = r.Text.Trim();
                    done();
                });
            }, alreadyClaimed: true);
            return;
        }
        Cue(m, () => Popup(m, false, _ => done()));
    }

    /// <summary>A step of a fight's presentation (CombatEngine): sound, music, woodcut or the map animation.</summary>
    private void PlayCue(CombatCue cue, Action done)
    {
        switch (cue.Kind)
        {
            case CombatCueKind.Effect: Audio.Sfx(cue.Code); break;
            case CombatCueKind.Mood: Audio.Music.SetMood(cue.Code); break;
            case CombatCueKind.QuietMood: Audio.Music.SetMoodQuiet(cue.Code); break;
            case CombatCueKind.NextMood: Audio.Music.SelectMood(cue.Code); break;
            case CombatCueKind.Track: Audio.Music.PlayTrack(cue.Code); break;
            case CombatCueKind.Woodcut:
                WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, (WoodcutKind)cue.Code, Audio.Music, done,
                    alreadyClaimed: true);
                return;
            case CombatCueKind.Animation when cue.Animation != null && ReferenceEquals(_stack.Top, Map):
                Map.PlayCombat(cue.Animation, done);
                return;
        }
        done();
    }

    /// <summary>Music, woodcut and politics screens that come before a message's popup.</summary>
    private void Cue(GameMessage m, Action next)
    {
        if (m.Kind != GameMessageKind.Sound) Audio.Play(m);
        if (m.Payload is PoliticsEvent pe)
        {
            if (ReportScenes.ShowEvent(_stack, ReportContext(), pe, () => Answered(m, 0, next))) return;
            if (pe.Key == "INDEPENDENCE")
            {
                WoodcutEvents.DeclareIndependence(_stack, _assets, _dialogs.Theme, Audio.Music, next);
                return;
            }
        }
        if (m.Payload is ContactMessage { Key: "INDIANWELCOME" } cm)
        {
            WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, WoodcutEvents.ForNativeContact(cm.TribeNation - 4),
                Audio.Music, next);
            return;
        }
        if (m.Payload is NativeMessage { Key: "LOSTCITY1" })
        {
            Audio.Music.PlayTrack(0x37);
            WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, WoodcutKind.TheFountainOfYouth, Audio.Music, next);
            return;
        }
        if (m.Payload is IReadOnlyList<VillageAction>)
        {
            WoodcutEvents.Trigger(_stack, _assets, _dialogs.Theme, H, WoodcutKind.EnteringIndianVillage, Audio.Music, next);
            return;
        }
        next();
    }

    /// <summary>A politics screen replaced the popup: the question is answered with the default.</summary>
    private static void Answered(GameMessage m, int answer, Action next)
    {
        m.Answer = answer;
        next();
    }

    /// <summary>
    /// The message's section with its variables and picture; questions whose section has no choices get the
    /// message's options (village actions, recruits, Founding Fathers, cargo holds…).
    /// </summary>
    private void Popup(GameMessage m, bool question, Action<int> answered)
    {
        // hunk93_start: a colony's notice scrolls the map to the colony unless the colony screen is open (0x76D3C).
        if (m.Kind == GameMessageKind.Colony && m.X >= 0 && ReferenceEquals(_stack.Top, Map)) Map.ShowTile(m.X, m.Y);
        SetVariables(m);
        var popup = _dialogs.Create(new PopupRequest { Section = m.Key!, Picture = PictureOf(m) });
        if (popup == null)
        {
            answered(question ? 1 : 0);
            return;
        }
        var options = OptionsOf(m, popup);
        if (options != null)
        {
            for (int i = 0; i < options.Count; i++) PopupParser.AddChoice(popup, options[i], i + 1);
            popup.Selected = popup.Choices.FirstOrDefault(c => !c.Disabled);
            popup.Layout();
        }
        else if (m.Key == "BUYWHICH" && m.Payload is IReadOnlyList<int> goods)
        {
            // Three "%STRINGn." choices and "Nothing": the missing goods are removed.
            popup.Choices.RemoveAll(c => c.Index >= goods.Count + 1 && c.Index <= 3);
            popup.Selected = popup.Choices.FirstOrDefault();
            popup.Layout();
        }
        _stack.Show(new PopupScene(popup, _dialogs.Renderer), s => answered(Math.Max(0, s.Result?.Choice ?? 0)));
    }

    /// <summary>The extra choices of a question, or null when the section's own are used.</summary>
    private List<string>? OptionsOf(GameMessage m, Popup popup)
    {
        if (popup.Choices.Count > 0) return null;
        if (m.ZoomChoice && _labels.Misc.Count > 35) return [_labels.Misc[34], _labels.Misc[35]];
        if (m.Payload is PoliticsEvent { OptionsKey: { } key } pe && key != pe.Key)
            return ListLines(key).Select(_dialogs.Variables.Substitute).ToList();
        if (m.Payload is IReadOnlyList<VillageAction> actions)
            return actions.Select(a => VillageActionLabel(a, m)).ToList();
        if (m.Key == "TRADEWHICH" && m.Payload is Unit u)
        {
            var list = new List<string>();
            for (int s = 0; s < u.HoldCount; s++)
            {
                int g = (int)u.GetCargoType(s);
                list.Add($"{u.CargoAmounts[s]} {(g < _rules.Cargo.Count ? _rules.Cargo[g].Name : "")}");
            }
            return list;
        }
        return m.Options.Count > 0 ? [.. m.Options] : null;
    }

    /// <summary>@ACTIONS of Names{LANG}.txt; "%F" is the nation whose mission is denounced.</summary>
    private string VillageActionLabel(VillageAction a, GameMessage m)
    {
        int i = (int)a - 1;
        string label = i >= 0 && i < _rules.Actions.Count ? _rules.Actions[i] : a.ToString();
        if (label.Contains("%F"))
        {
            string who = "";
            int s = State.Settlements.FindIndex(s => s.X == m.X && s.Y == m.Y);
            if (s >= 0 && (sbyte)State.Settlements[s].Mission >= 0)
                who = Session.Politics.NationAdjective(State.Settlements[s].Mission & 0x0F);
            label = label.Replace("%F", who);
        }
        return label;
    }

    /// <summary>The lines of a list section up to the first blank line.</summary>
    private List<string> ListLines(string section)
    {
        var lines = new List<string>();
        foreach (var line in _dialogs.Text.Section(section) ?? [])
        {
            if (line.Length == 0) break;
            if (line.StartsWith('@')) continue;
            lines.Add(line);
        }
        return lines;
    }

    private void SetVariables(GameMessage m)
    {
        var v = _dialogs.Variables;
        for (int i = 0; i < m.Strings.Length; i++) v.SetString(i, m.Strings[i] ?? "");
        for (int i = 0; i < m.Numbers.Length; i++) v.SetNumber(i, m.Numbers[i]);
        if (m.Payload is ContactMessage cm) SetContactStrings(cm);
        if (m.Payload is PoliticsEvent pe)
            foreach (var l in pe.ListStrings)
            {
                var lines = ListLines(l.List);
                v.SetString(l.Slot, l.Index >= 0 && l.Index < lines.Count ? lines[l.Index] : "");
            }
        v.Year = H.Year;
        v.Country = Session.Politics.NationCountry(Player, 1);
    }

    /// <summary>
    /// The contact texts use the string slots differently (FUN_000615b4 / FUN_0006167e); the logic's message only
    /// carries tribe / colony / goods in slots 0..2, so the slots each section reads are filled here.
    /// </summary>
    private void SetContactStrings(ContactMessage cm)
    {
        var v = _dialogs.Variables;
        var p = Session.Politics;
        int tribe = cm.TribeNation - 4;
        string colony = cm.Colony >= 0 && cm.Colony < State.Colonies.Count ? State.Colonies[cm.Colony].Name : "";
        string goods = cm.Goods >= 0 && cm.Goods < _rules.Cargo.Count ? _rules.Cargo[cm.Goods].Name : "";
        switch (cm.Key)
        {
            case "INDIANWELCOME":
                v.SetString(0, p.NationAdjective(cm.TribeNation));
                int level = tribe >= 0 && tribe < _rules.Tribes.Count ? _rules.Tribes[tribe].Level : -1;
                v.SetString(1, level >= 0 && level < _rules.Levels.Count ? _rules.Levels[level].Settlements : "");
                break;
            case "INDIANPEACE" or "INDIANCOMMENT":
                v.SetString(0, p.NationPlural(cm.TribeNation));
                v.SetString(1, p.NationPlural(cm.Nation));
                break;
            case "INDIANCITY" or "INDIANWAGONS":
                v.SetString(0, p.NationAdjective(cm.Nation));
                v.SetString(1, p.NationAdjective(cm.TribeNation));
                v.SetString(2, goods);
                v.SetString(3, colony);
                break;
            case "INDIANBEGFOOD":
                v.SetString(0, p.NationAdjective(cm.TribeNation));
                v.SetString(1, colony);
                break;
        }
    }

    /// <summary>The native leader beside contact and village popups (FUN_0001d0c0), calm or angry.</summary>
    private PopupPicture? PictureOf(GameMessage m)
    {
        if (m.Payload is Logic.Units.TutorialPicture tp) return tp.Number >= 0 ? PopupPicture.Mss(tp.Number) : null;   // FUN_0001d106
        int tribe = m.Payload switch
        {
            ContactMessage c => c.TribeNation - 4,
            NativeMessage { Tribe: >= 0 } n => n.Tribe,
            _ => -1,
        };
        if (tribe < 0 || tribe >= State.Tribes.Length) return null;
        int nation = m.Nation is >= 0 and < 4 ? m.Nation : Player;
        return PopupPicture.Indian(tribe, Session.Natives.Tension(tribe, nation));
    }

    /// <summary>Debug.txt (the cheat messages).</summary>
    private Dialogs? DebugDialogs()
    {
        if (_debugDialogs != null) return _debugDialogs;
        try
        {
            _debugDialogs = new Dialogs(_dialogs.Theme, new TextFileSections(GameText.Decode(_assets.Bytes("Debug.txt"))),
                _dialogs.Variables, _dialogs.Pictures);
        }
        catch (Exception e) when (e is FileNotFoundException or KeyNotFoundException or InvalidDataException or IOException)
        {
            return null;
        }
        return _debugDialogs;
    }

    internal ReportContext ReportContext() =>
        new(_assets, State, Player, _rules, _labels, _dialogs.Theme, _dialogs, _saveDirectory);
}
