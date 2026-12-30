using System.Numerics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;
using Raylib_cs;

namespace Colonization.App.Windowed;

/// <summary>Draws the on-screen action bar and choice panel (<see cref="ActionBarLayout"/>) with Raylib primitives.</summary>
internal static class ActionBarRenderer
{
    private static readonly Color Background = new(24, 16, 8, 255);
    private static readonly Color Face = new(112, 76, 40, 255);
    private static readonly Color FacePressed = new(176, 128, 64, 255);
    private static readonly Color Edge = new(220, 184, 120, 255);
    private static readonly Color Label = new(250, 240, 210, 255);

    public static void Draw(ActionBarLayout layout, IReadOnlyList<ContextAction> actions, int pressed, Vector2 dpi)
    {
        Raylib.DrawRectangleRec(ToLogical(layout.Bar, dpi), Background);
        for (int i = 0; i < layout.Buttons.Count && i < actions.Count; i++)
        {
            var r = ToLogical(layout.Buttons[i], dpi);
            Raylib.DrawRectangleRec(r, i == pressed ? FacePressed : Face);
            Raylib.DrawRectangleLinesEx(r, MathF.Max(1, r.Height / 16), Edge);
            string text = actions[i].Label;
            int size = (int)MathF.Max(10, r.Height * 0.45f);
            int width = Raylib.MeasureText(text, size);
            while (width > r.Width - 8 && size > 8) width = Raylib.MeasureText(text, --size);
            Raylib.DrawText(text, (int)(r.X + (r.Width - width) / 2), (int)(r.Y + (r.Height - size) / 2), size, Label);
        }
    }

    private static readonly Color FaceSelected = new(150, 104, 48, 255);
    private static readonly Color FaceDisabled = new(56, 40, 24, 255);
    private static readonly Color LabelDisabled = new(150, 136, 110, 255);

    /// <summary>The choice panel; <paramref name="pressed"/> is the index into its targets held down (or −1).</summary>
    public static void DrawChoices(ChoicePanelLayout panel, ChoiceList list, int pressed, Vector2 dpi)
    {
        var p = ToLogical(panel.Panel, dpi);
        Raylib.DrawRectangleRec(p, Background);
        if (!panel.Title.IsEmpty && list.Title != null)
        {
            var t = ToLogical(panel.Title, dpi);
            DrawLabel(list.Title, t, Edge, left: true);
        }
        for (int k = 0; k < panel.Targets.Count; k++)
        {
            var target = panel.Targets[k];
            var r = ToLogical(target.Rect, dpi);
            bool enabled = true, selected = false;
            string text;
            switch (target.Kind)
            {
                case ChoiceTargetKind.Item:
                    var c = list.Items[target.Item];
                    enabled = c.Enabled;
                    selected = target.Item == list.Selected;
                    text = (c.Checked is { } on ? (on ? "[x] " : "[ ] ") : "") + c.Label;
                    break;
                case ChoiceTargetKind.ScrollUp: text = "^"; enabled = panel.First > 0; break;
                case ChoiceTargetKind.ScrollDown: text = "v"; enabled = panel.First + panel.Visible < list.Items.Count; break;
                case ChoiceTargetKind.Less: text = "< " + list.Less!.Label; break;
                default: text = list.More!.Label + " >"; break;
            }
            Raylib.DrawRectangleRec(r, k == pressed ? FacePressed : !enabled ? FaceDisabled : selected ? FaceSelected : Face);
            Raylib.DrawRectangleLinesEx(r, MathF.Max(1, r.Height / (selected ? 10 : 16)), Edge);
            DrawLabel(text, r, enabled ? Label : LabelDisabled, left: target.Kind == ChoiceTargetKind.Item);
        }
    }

    /// <summary>Text fitted into the rectangle: shrunk down to 10 px, then cut with "...".</summary>
    private static void DrawLabel(string text, Rectangle r, Color color, bool left)
    {
        int size = (int)MathF.Max(10, r.Height * 0.4f);
        float room = r.Width - r.Height * 0.4f;
        int width = Raylib.MeasureText(text, size);
        while (width > room && size > 10) width = Raylib.MeasureText(text, --size);
        if (width > room)
        {
            int n = text.Length;
            while (n > 1 && Raylib.MeasureText(text[..n] + "...", size) > room) n--;
            text = text[..n].TrimEnd() + "...";
            width = Raylib.MeasureText(text, size);
        }
        float x = left ? r.X + r.Height * 0.2f : r.X + (r.Width - width) / 2;
        Raylib.DrawText(text, (int)x, (int)(r.Y + (r.Height - size) / 2), size, color);
    }

    private static Rectangle ToLogical(PixelRect p, Vector2 dpi) => new(p.X / dpi.X, p.Y / dpi.Y, p.Width / dpi.X, p.Height / dpi.Y);
}
