using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>Outcome of a popup (FUN_0001c1a0 return values and side globals).</summary>
/// <param name="Choice">Selected 1-based choice, 0 when none, −1 when cancelled (Esc).</param>
/// <param name="Help">Help was requested (F1 / right button, DAT_00076b88).</param>
/// <param name="CheckboxMask">Checkbox states, bit n−1 = choice n (DAT_00076b74, FUN_0001d082).</param>
/// <param name="Text">Edited field text (DAT_0007a2a0) for text/number input popups.</param>
/// <param name="Key">Key that closed a choice-less popup (flag 0x80), else 0.</param>
public sealed record PopupResult(int Choice, bool Help, uint CheckboxMask, string? Text, int Key)
{
    public bool Cancelled => Choice < 0;

    /// <summary>FUN_0001d082: state of checkbox choice <paramref name="n"/> (1-based).</summary>
    public bool IsChecked(int n) => n >= 1 && n <= 32 && (CheckboxMask & (1u << (n - 1))) != 0;

    /// <summary>FUN_00011b58 (atoi) of the field text, as FUN_0001d1c0 stores in DAT_0007a2f0.</summary>
    public int Number
    {
        get
        {
            int n = 0, i = 0;
            string t = (Text ?? "").TrimStart();
            bool neg = i < t.Length && t[i] == '-';
            if (neg) i++;
            while (i < t.Length && char.IsAsciiDigit(t[i])) n = n * 10 + (t[i++] - '0');
            return neg ? -n : n;
        }
    }
}

/// <summary>
/// The modal popup loop FUN_0001c1a0 as a scene. Mouse/touch: holding the primary button over a row
/// selects it, releasing activates it (so a tap selects and activates); holding inside the popup off
/// the rows suppresses the release. Keys: Enter/Space activate, Esc cancels, 8/2 (or the cursor keys)
/// move, hotkeys pick, F1/secondary button ask for help, text fields edit. Windowed popups also close
/// (with no choice) by their window's close gadget and, without choices, by the Continue gadget. For touch hosts the scene
/// publishes OK/Cancel/Help context actions and a text-input request while a field is shown.
/// </summary>
public sealed class PopupScene : Scene
{
    private readonly PopupRenderer _renderer;
    private readonly bool _numeric;
    private bool _noClick;
    private bool _pressedInside;
    private PopupGadget _gadget;
    private bool _gadgetHover;
    private int _closeKey;
    private readonly List<ContextAction> _actions = [];

    public PopupScene(Popup popup, PopupRenderer renderer, bool numeric = false)
    {
        Popup = popup;
        _renderer = renderer;
        _numeric = numeric;
        if (popup.Fields.Count > 0 || popup.Choices.Count > 0)
        {
            _actions.Add(new ContextAction(popup.Flags.HasFlag(PopupFlags.Checkbox) ? "Done" : "OK", GameKeys.Enter));
            _actions.Add(new ContextAction("Cancel", GameKeys.Escape));
            if (popup.Choices.Count > 0)
            {
                _actions.Add(new ContextAction("Up", '8'));
                _actions.Add(new ContextAction("Down", '2'));
            }
        }
        else if (popup.IconLines.Count > 0)
        {
            _actions.Add(new ContextAction("OK", GameKeys.Enter));
            _actions.Add(new ContextAction("Cancel", GameKeys.Escape));
            _actions.Add(new ContextAction("Up", '8'));
            _actions.Add(new ContextAction("Down", '2'));
        }
        else _actions.Add(new ContextAction("OK", GameKeys.Enter));
        if (numeric && popup.Fields.Count > 0)
        {
            var f = popup.Fields[0];
            int def = int.TryParse(f.Text.Trim(), out int d) ? d : 0;
            int max = f.MaxLength >= 9 ? int.MaxValue : (int)Math.Pow(10, f.MaxLength) - 1;
            Amounts = [.. new[] { def, 100, 50, 25, 10, 1 }.Where(a => a > 0 && a <= max && (def <= 0 || a <= def)).Distinct()];
        }
        if (popup.HelpAvailable) _actions.Add(new ContextAction("Help", GameKeys.F1));
    }

    public Popup Popup { get; }

    /// <summary>Set when the scene finishes.</summary>
    public PopupResult? Result { get; private set; }

    public override TextInputRequest? TextInput =>
        Popup.Fields.Count > 0 && !IsFinished ? new TextInputRequest(Popup.Fields[0].Text, Popup.Fields[0].MaxLength, _numeric) : null;

    public override IReadOnlyList<ContextAction> ContextActions => _actions;

    /// <summary>Longest <see cref="ChoiceList.Title"/> published (the full text is on the screen).</summary>
    public const int TitleLength = 120;

    /// <summary>The selectable rows (separators left out) for touch hosts; <see cref="GameKeys.Choice"/>(i) picks row i.</summary>
    public override ChoiceList? Choices
    {
        get
        {
            var p = Popup;
            if (IsFinished || p.Flags.HasFlag(PopupFlags.DrawOnly)) return null;
            if (p.Fields.Count > 0)
                return _numeric && Amounts.Length > 0 ? new ChoiceList(Title(), [.. Amounts.Select(a => new Choice(a.ToString()))]) : null;
            if (p.Choices.Count == 0)
            {
                if (p.IconLines.Count == 0) return null;
                var lines = p.IconLines.Take(GameKeys.MaxChoices).ToList();
                return new ChoiceList(Title(), [.. lines.Select(l => new Choice(ChoiceList.Plain(l.Text ?? "")))],
                    p.IconSelected == null ? -1 : lines.IndexOf(p.IconSelected));
            }
            bool checkbox = p.Flags.HasFlag(PopupFlags.Checkbox);
            var items = new List<Choice>();
            int selected = -1;
            foreach (var c in Listed())
            {
                if (c == p.Selected) selected = items.Count;
                items.Add(new Choice(ChoiceList.Plain(c.Label), !c.Disabled, checkbox ? c.Checked : null));
            }
            return new ChoiceList(Title(), items, selected);
        }
    }

    private string? Title()
    {
        var p = Popup;
        string title = ChoiceList.Plain(string.Join(' ', p.Texts.Select(t => t.Text).Concat(p.Fields.Select(f => f.Prompt))));
        if (title.Length > TitleLength) title = title[..(TitleLength - 1)].TrimEnd() + "\u2026";
        return title.Length > 0 ? title : null;
    }

    /// <summary>
    /// DEVIATION (touch): quick amounts for a number field (FUN_0001d1c0), so touch users need not type — the
    /// default the game offers, then 100, 50, 25, 10 and 1 up to that default (all of them without one).
    /// Picking one enters it and closes the popup as Enter would.
    /// </summary>
    public int[] Amounts { get; } = [];

    private IEnumerable<PopupChoice> Listed() => Popup.Choices.Where(c => c.Text.Length > 0).Take(GameKeys.MaxChoices);

    /// <summary>A choice button: acts as a tap on that row (select and close, or toggle a checkbox).</summary>
    private void Pick(int index)
    {
        if (Popup.Choices.Count == 0)
        {
            // DEVIATION (touch): picking an icon line acts as a click on it (select, then the release).
            var line = Popup.IconLines.Take(GameKeys.MaxChoices).ElementAtOrDefault(index);
            if (line == null) return;
            Popup.IconSelected = line;
            ReleaseIcon();
            return;
        }
        var c = Listed().ElementAtOrDefault(index);
        if (c == null || c.Disabled) return;
        Popup.Selected = c;
        if (Popup.Flags.HasFlag(PopupFlags.Checkbox)) c.Checked = !c.Checked;
        else Close(c.Index);
    }

    public override void Render(Surface surface) => _renderer.Draw(surface, Popup, _gadgetHover ? _gadget : PopupGadget.None);

    /// <summary>Intuition gadget of the popup window under a screen position.</summary>
    public PopupGadget GadgetAt(int x, int y)
    {
        var p = Popup;
        if (!p.Windowed) return PopupGadget.None;
        if (p.CloseGadget.Contains(x, y)) return PopupGadget.Close;
        if (p.HasContinue && p.ContinueGadget.Contains(x, y)) return PopupGadget.Continue;
        return PopupGadget.None;
    }

    public override void Update(InputState input, TimeSpan dt)
    {
        if (IsFinished) return;
        HandlePointer(input);
        while (!IsFinished && input.TryReadKey(out int key)) HandleKey(key);
    }

    /// <summary>Choice row under a screen position (disabled rows excluded), or null.</summary>
    public PopupChoice? ChoiceAt(int x, int y)
    {
        var p = Popup;
        if (!p.Bounds.Contains(x, y)) return null;
        int rowH = p.ChoiceRowHeight;
        for (int i = 0; i < p.Choices.Count; i++)
        {
            int top = p.ChoiceY + i * rowH - 1;
            if (y >= top && y < top + rowH) return p.Choices[i].Disabled ? null : p.Choices[i];
        }
        return null;
    }

    private void HandlePointer(InputState input)
    {
        var p = Popup;
        // Intuition gadgets (GADGIMMEDIATE|RELVERIFY): they act when released over themselves. The close
        // gadget (IDCMP_CLOSEWINDOW, 0x74532) and Continue (GADGETUP id 0x74538) both leave FUN_0001c1a0
        // with the selection cleared.
        if (input.WasPressed(MouseButtons.Left))
            _gadget = GadgetAt(input.MouseX, input.MouseY);
        if (_gadget != PopupGadget.None)
        {
            _gadgetHover = GadgetAt(input.MouseX, input.MouseY) == _gadget;
            if (input.WasReleased(MouseButtons.Left) || !input.IsHeld(MouseButtons.Left))
            {
                bool hit = _gadgetHover;
                _gadget = PopupGadget.None;
                _gadgetHover = false;
                if (hit) Dismiss();
            }
            return;
        }
        if (input.WasPressed(MouseButtons.Left)) _pressedInside = true;
        // Button held: hit-test every poll (0x1c34c..0x1c44a). Outside the popup deselects; a disabled
        // row or the area off the rows selects nothing.
        if (input.IsHeld(MouseButtons.Left) || input.WasPressed(MouseButtons.Left) || input.WasReleased(MouseButtons.Left))
        {
            int x = input.MouseX, y = input.MouseY;
            if (!p.Bounds.Contains(x, y))
            {
                if (p.Choices.Count > 0) p.Selected = null;
                p.IconSelected = null;
                _noClick = false;
            }
            else if (p.Choices.Count == 0 && p.IconLines.Count > 0)
            {
                // 0x1c3e8: the icon line under the pointer is selected; off the lines the release is ignored.
                var line = p.IconLineAt(y);
                if (line != null) p.IconSelected = line;
                _noClick = line == null;
            }
            else
            {
                var hit = ChoiceAt(x, y);
                if (hit != null) p.Selected = hit;
                // The no-click flag ($3c) is set when choices exist but no row was hit.
                _noClick = hit == null && p.Choices.Count > 0;
            }
        }
        if (input.WasReleased(MouseButtons.Left) && _pressedInside)
        {
            _pressedInside = false;
            if (!_noClick) Release(p.Bounds.Contains(input.MouseX, input.MouseY));
        }
        // 0x1c906: secondary button (touch: long-press) asks for help when available.
        if (input.WasReleased(MouseButtons.Right) && p.HelpAvailable)
        {
            p.HelpRequested = true;
            Close(p.Selected?.Index ?? 0);
        }
    }

    // Release branch of FUN_0001c1a0 (0x1c86e..0x1c904; DAT_00077938 = button released, FUN_0002fb5e).
    private void Release(bool inside)
    {
        var p = Popup;
        if (p.Choices.Count > 0)
        {
            if (p.Selected != null)
            {
                if (p.Flags.HasFlag(PopupFlags.Checkbox)) p.Selected.Checked = !p.Selected.Checked;
                else Close(p.Selected.Index);
            }
            else if ((p.Flags & (PopupFlags.ClickAnywhere | PopupFlags.ClickCloses)) == (PopupFlags.ClickAnywhere | PopupFlags.ClickCloses))
                Close(0);
        }
        else if (p.IconLines.Count > 0)
        {
            if (p.IconSelected != null) ReleaseIcon();
            else if (p.Flags.HasFlag(PopupFlags.ClickCloses)) Close(0);
        }
        else if (p.Flags.HasFlag(PopupFlags.ClickCloses))
            Close(0);
        // DEVIATION: the original closes a windowed message popup only by a key, its Continue gadget or the
        // window's close gadget, and a click-to-close one (flag 0x08) by any click. So that touch users can
        // also dismiss it by tapping its text, a click inside it acts as a key press here.
        else if (inside && p.Fields.Count == 0)
            Close(0);
    }

    private void HandleKey(int key)
    {
        var p = Popup;
        if (p.Fields.Count > 0)
        {
            var f = p.Fields[0];
            if (GameKeys.ChoiceIndex(key) is var amount and >= 0)
            {
                if (amount < Amounts.Length)
                {
                    f.Text = Amounts[amount].ToString();
                    f.Untouched = false;
                    Close(0);
                }
                return;
            }
            switch (key)
            {
                case GameKeys.Backspace:
                    if (f.Text.Length > 0) f.Text = f.Text[..^1];
                    f.Untouched = false;
                    return;
                case GameKeys.Enter:
                    Close(0);
                    return;
                case GameKeys.Escape:
                    Close(-1);
                    return;
                case GameKeys.F1:
                    if (p.HelpAvailable)
                    {
                        p.HelpRequested = true;
                        Close(0);
                    }
                    return;
                case GameKeys.Delete:
                    if (f.Untouched) f.Text = "";
                    f.Untouched = false;
                    return;
            }
            if (GameKeys.IsCharacter(key) && (!_numeric || char.IsAsciiDigit((char)key)))
            {
                if (f.Untouched)
                {
                    f.Text = "";
                    f.Untouched = false;
                }
                if (f.Text.Length < f.MaxLength) f.Text += (char)key;
            }
            return;
        }

        if (GameKeys.ChoiceIndex(key) is var pick and >= 0)
        {
            if (p.Choices.Count > 0) Pick(pick);
            return;
        }
        key = GameKeys.ToKeypad(key);
        if (key is >= 'a' and <= 'z') key -= 0x20;

        if (p.Choices.Count == 0)
        {
            if (key == GameKeys.Escape) Close(-1);
            else if (key is '2' or '8')
            {
                // 0x1c5c0 / 0x1c5ee: next line ('2', wrapping to the first) or previous ('8', wrapping to the last).
                p.Flags |= PopupFlags.KeyUsed;
                var l = p.IconLines;
                if (l.Count == 0) return;
                int i = p.IconSelected == null ? -1 : l.IndexOf(p.IconSelected);
                p.IconSelected = key == '2'
                    ? (i < 0 || i + 1 >= l.Count ? l[0] : l[i + 1])
                    : (i <= 0 ? l[^1] : l[i - 1]);
            }
            else
            {
                // 0x1c63a: any other key closes, unless it wakes the selected icon's unit.
                p.Flags |= PopupFlags.KeyUsed;
                if (WakeSelected()) return;
                _closeKey = key;
                Close(0);
            }
            return;
        }

        bool checkbox = p.Flags.HasFlag(PopupFlags.Checkbox);
        switch (key)
        {
            case GameKeys.Enter or GameKeys.Space or GameKeys.F1:
                if (p.Selected == null) return;
                if (checkbox)
                {
                    if (key == GameKeys.Enter) Close(0);
                    else p.Selected.Checked = !p.Selected.Checked;
                    return;
                }
                if (key == GameKeys.F1)
                {
                    if (!p.HelpAvailable) return;
                    p.HelpRequested = true;
                }
                Close(p.Selected.Index);
                return;
            case GameKeys.Escape:
                Close(-1);
                return;
            case '2':
                Step(+1);
                return;
            case '8':
                Step(-1);
                return;
        }
        foreach (var c in p.Choices)
        {
            if (c.Disabled || c.Hotkey == 0 || c.Hotkey != key) continue;
            p.Selected = c;
            if (checkbox) c.Checked = !c.Checked;
            else Close(c.Index);
            return;
        }
    }

    private void Step(int dir)
    {
        var p = Popup;
        int n = p.Choices.Count;
        int i = p.Selected == null ? (dir > 0 ? -1 : n) : p.Choices.IndexOf(p.Selected);
        for (int k = 0; k < n; k++)
        {
            i = ((i + dir) % n + n) % n;
            if (!p.Choices[i].Disabled)
            {
                p.Selected = p.Choices[i];
                return;
            }
        }
    }

    /// <summary>0x1c8bc: releasing the button on the selected icon line wakes its unit or closes with its id.</summary>
    private void ReleaseIcon()
    {
        if (!WakeSelected()) Close(0);
    }

    /// <summary>0x1c64a / 0x1c8ca: icon mode — a selected unit with orders has them cleared (and the popup stays).</summary>
    private bool WakeSelected()
    {
        var p = Popup;
        return p.IconSelected != null && p.Flags.HasFlag(PopupFlags.IconMode) && p.WakeIcon?.Invoke(p.IconSelected.Icon) == true;
    }

    /// <summary>0x1c3b8/0x1c3d0: close gadget or Continue — no choice, checkbox states and field text kept.</summary>
    private void Dismiss()
    {
        Popup.Selected = null;
        Close(0);
    }

    private void Close(int result)
    {
        var p = Popup;
        if (result == 0 && p.Selected != null && p.Choices.Count > 0) result = p.Selected.Index;
        // 0x1c982: otherwise the selected icon line's id (+6).
        else if (result == 0 && p.IconSelected != null) result = p.IconSelected.Id;
        p.Result = result;
        uint mask = 0;
        foreach (var c in p.Choices)
            if (c.Checked && c.Index is >= 1 and <= 32) mask |= 1u << (c.Index - 1);
        Result = new PopupResult(result, p.HelpRequested, mask, p.Fields.Count > 0 ? p.Fields[0].Text : null, _closeKey);
        Finish();
    }
}
