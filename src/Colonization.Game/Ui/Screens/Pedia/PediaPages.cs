using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Pedia;

/// <summary>What a drawn Colonizopedia page asked the text engine for (FUN_000407d8 arguments).</summary>
/// <param name="Section">Pedia{LANG}.txt section, e.g. "UNIT3".</param>
/// <param name="Name">Popup variable 0 (the entry name).</param>
/// <param name="TextY">Requested popup y (0x76b7a).</param>
/// <param name="Text">The laid-out entry text, or null when the section is missing.</param>
public sealed record PediaPageInfo(PediaTopic Topic, string Section, string Name, int TextY, Popup? Text);

/// <summary>
/// The Colonizopedia entry pages of hunk81: cargo FUN_00040a74, unit FUN_00040cd0, terrain FUN_00041404,
/// skill FUN_00041d4e, building FUN_00042112, founding father FUN_000424b8 and concept FUN_000425f6.
/// Each page tiles the woodtile (FUN_0004086e), draws the two header lines, its pictures and statistics,
/// then the entry text from Pedia{LANG}.txt in the small font (FUN_000407d8).
/// </summary>
public sealed class PediaPages
{
    private readonly PediaContent _c;
    private readonly UnitFigure _figure;

    public PediaPages(PediaContent content)
    {
        _c = content;
        _figure = new UnitFigure(content);
    }

    private PopupRenderer R => _c.Dialogs.Renderer;
    private BitmapFont Small => _c.Theme.SmallFont;
    private int C0 => _c.Rules.Colors.C0;
    private int C1 => _c.Rules.Colors.C1;
    private string Misc(int i) => _c.Misc(i);

    /// <summary>FUN_0004086e: the whole screen tiled with the woodtile.</summary>
    public void DrawBackground(Surface s) => R.FillBackground(s, 0, 0, Surface.ScreenWidth, Surface.ScreenHeight, UiPens.WoodBackground);

    /// <summary>FUN_00025468: small-font text; returns the end x.</summary>
    private int Text(Surface s, string text, int x, int y, int pen) => R.DrawText(s, Small, text, x, y, pen);

    /// <summary>FUN_000254f4: small-font text centred in [x0, x0 + w).</summary>
    private void Centered(Surface s, string text, int x0, int w, int y, int pen) =>
        Text(s, text, Math.Max(0, x0 + w / 2 - Small.Measure(text) / 2), y, pen);

    /// <summary>FUN_000148ec: rectangle outline from (x0, y0) to (x1, y1).</summary>
    private void Outline(Surface s, int x0, int y0, int x1, int y1, int pen)
    {
        byte c = _c.Theme.Color(pen);
        s.HLine(x0, y0, x1 - x0, c);
        s.HLine(x0, y1, x1 - x0, c);
        s.VLine(x0, y0, y1 - y0, c);
        s.VLine(x1, y0, y1 - y0, c);
    }

    /// <summary>FUN_000169d0: 1-based frame of a sheet.</summary>
    private static void Sprite(Surface s, SpriteSheet sheet, int frame, int x, int y) =>
        s.DrawFrame(sheet.Frames[frame - 1], x, y);

    /// <summary>
    /// The header every page starts with: "ENCYCLOPEDIA OF COLONIZATION" (LABELS MISC 108) centred at y 5,
    /// then "(name: category)" (FUN_0004077e) below it. Returns the y of the second line.
    /// </summary>
    private int Header(Surface s, PediaCategory cat, string name)
    {
        Centered(s, Misc(108), 0, 320, 5, C1);
        int y2 = Small.Height + 7;
        Centered(s, "(" + name + ": " + _c.CategoryNames[(int)cat] + ")", 0, 320, y2, C1);
        return y2;
    }

    /// <summary>Draws the page of <paramref name="topic"/>; <paramref name="nation"/> owns the unit-page figures.</summary>
    public PediaPageInfo Draw(Surface s, PediaTopic topic, int nation = 0)
    {
        DrawBackground(s);
        var (section, name, textY) = topic.Category switch
        {
            PediaCategory.Cargo => Cargo(s, topic.Id),
            PediaCategory.Unit => Unit(s, topic.Id, nation),
            PediaCategory.Terrain => Terrain(s, topic.Id),
            PediaCategory.Skill => Skill(s, topic.Id),
            PediaCategory.Building => Building(s, topic.Id),
            PediaCategory.FoundingFather => Simple(s, topic, _c.Rules.Fathers[topic.Id].Name, "FATHER"),
            PediaCategory.Concept => Simple(s, topic, _c.Labels.PediaMiscellaneous[topic.Id], "MISC"),
            _ => throw new ArgumentOutOfRangeException(nameof(topic)),
        };
        var popup = EntryText(s, section, name, textY);
        return new PediaPageInfo(topic, section, name, textY, popup);
    }

    /// <summary>
    /// FUN_000407d8: the entry text as a frameless, draw-only popup (FUN_0001d16a flags, bit 5 of 0x76b77)
    /// centred horizontally at the requested y, in the small font (0x76be6 = fonttiny).
    /// </summary>
    private Popup? EntryText(Surface s, string section, string name, int y)
    {
        _c.Dialogs.Variables.SetString(0, name);
        var popup = _c.Dialogs.Create(new PopupRequest
        {
            Section = section,
            Flags = PopupFlags.ClickCloses | PopupFlags.Frameless | PopupFlags.DrawOnly,
            X = -1,
            Y = y,
        });
        if (popup == null) return null;
        popup.Font = Small;
        popup.Layout();
        R.Draw(s, popup);
        return popup;
    }

    /// <summary>FUN_000424b8 (founding father) and FUN_000425f6 (concept): header and text only.</summary>
    private (string, string, int) Simple(Surface s, PediaTopic t, string name, string prefix)
    {
        int y2 = Header(s, t.Category, name);
        return (prefix + t.Id, name, y2 + Small.Height + 14);
    }

    // ---- Cargo ---------------------------------------------------------------------------------

    /// <summary>
    /// FUN_00040a74: one row per related good (raw material and product), each with the producing
    /// expert's skill icon, seven overlapping cargo icons and "Name (With Expert …)".
    /// </summary>
    private (string, string, int) Cargo(Surface s, int cargo)
    {
        string name = _c.Rules.Cargo[cargo].Name;
        int y2 = Header(s, PediaCategory.Cargo, name);
        int cy = y2 + Small.Height + 14;
        (int Cargo, int Alt)[] rows = cargo switch
        {
            0 => [(0, 0), (-1, -1)],
            8 or 13 => [(cargo, -1)],
            7 => [(7, 7)],
            6 or 14 or 15 => [(6, 6), (14, 14), (15, 15)],
            5 => [(5, 5), (16, 13)],
            < 8 => [(cargo, cargo), (cargo + 8, cargo + 8)],
            _ => [(cargo - 8, cargo - 8), (cargo, cargo)],
        };
        foreach (var (c, alt) in rows)
        {
            CargoRow(s, c, alt, cy);
            cy += 20;
        }
        return ("CARGO" + cargo, name, cy + 10);
    }

    /// <summary>FUN_0004092a: one cargo row at y.</summary>
    private void CargoRow(Surface s, int cargo, int alt, int y)
    {
        int x = 10;
        int icon = cargo == 16 ? 0x37 : cargo + 0x17;
        string name;
        if (cargo < 0)
        {
            // Fish: icon 0x3a, LABELS MISC 177, caught by the expert fisherman (skill 8).
            icon = 0x3a;
            name = Misc(177);
            alt = 8;
        }
        else name = _c.Rules.Cargo[cargo].Name;
        if (alt >= 0)
        {
            Sprite(s, _c.Icons, 0x52 + alt, 10, y - 2);
            x = 24;
        }
        Sprite(s, _c.Icons, icon, x, y);
        x += 16;
        for (int i = 0; i < 6; i++)
        {
            Sprite(s, _c.Icons, icon, x, y);
            x += 4;
        }
        if (alt >= 0) name += " (" + Misc(178) + " " + _c.Rules.Jobs[alt].ExpertName + ")";
        Text(s, name, x + 12, y + 4, C0);
    }

    // ---- Unit ----------------------------------------------------------------------------------

    /// <summary>FUN_00040cd0: the unit's figures, name and combat/move statistics.</summary>
    private (string, string, int) Unit(Surface s, int type, int nation)
    {
        var u = _c.Rules.Units[type];
        int y2 = Header(s, PediaCategory.Unit, u.Name);
        int cy = y2 + Small.Height + 14;
        int x;
        if (type == 0)
        {
            // 0x40dde: every profession of a colonist, 17 per row.
            _figure.Draw(s, 0, 0x1c, nation, 8, cy);
            x = 26;
            int count = 1;
            for (int p = 25; p <= 27; p++)
            {
                _figure.Draw(s, 0, p, nation, x, cy);
                x += 18;
                count++;
            }
            for (int p = 0; p <= 22; p++)
            {
                if (p is 18 or 19) continue;
                _figure.Draw(s, 0, p, nation, x, cy);
                x += 18;
                if (++count >= 17)
                {
                    count = 0;
                    x = 8;
                    cy += 20;
                }
            }
        }
        else if (type is >= 1 and <= 5)
        {
            // 0x40eac: the plain unit and its expert version.
            int expert = Logic.Colonies.ColonyTables.UnitJob[type];
            _figure.Draw(s, type, 0x13, nation, 8, cy);
            _figure.Draw(s, type, expert == 23 ? 0x15 : expert, nation, 26, cy);
            x = 44;
        }
        else
        {
            _figure.Draw(s, type, 0x13, nation, 8, cy);
            x = 26;
            if (type == 11)
            {
                // 0x40f34: artillery is shown damaged too.
                _figure.Draw(s, type, 0x13, nation, 26, cy, damaged: true);
                x = 44;
            }
        }

        string line = u.Name;
        if (type is >= 1 and <= 5)
            line += " (" + Misc(106) + " " + _c.Rules.Jobs[Logic.Colonies.ColonyTables.UnitJob[type]].ExpertName + ")";
        if (type == 11)
        {
            line += " (" + Misc(106) + " " + Misc(201) + " " + u.Name;
            if (!_c.French) line += ")";
        }
        Text(s, line, x, cy + 6, C0);

        int sy = cy + 24;
        string stats = Misc(179) + ": " + u.Defense;
        if (type == 11)
            stats += "   (" + Misc(180) + ": +" + (u.Attack - u.Defense) + " " + Misc(201) + ": -2)";
        else if (type is 1 or 4)
            stats += "   (" + Misc(65) + ": " + (u.Attack * 3 >> 1) + ")";
        stats += "   " + Misc(182) + ": " + u.MovesThirds / 3;
        if (u.Holds > 0) stats += "   (" + Misc(181) + ": " + u.Holds + ")";
        Text(s, stats, 8, sy, C0);
        return ("UNIT" + type, u.Name, sy + 12);
    }

    // ---- Terrain -------------------------------------------------------------------------------

    /// <summary>0x7706c: the special resource of each terrain type.</summary>
    private static readonly int[] TerrainResource =
        [6, 1, 2, 3, 4, 5, 6, 6, 9, 1, 8, 9, 10, 10, 6, 6, 9, 1, 8, 9, 10, 10, 6, 6, -1, 7, -1, 12, 13];

    /// <summary>0x78135: PHYS0 edge-blend offset of each cell of the 3×3 preview.</summary>
    private static readonly int[] PreviewBlend = [5, 7, 6, 13, 15, 14, 9, 11, 10];

    /// <summary>FUN_0004e972: production bonus of a resource for a good (−1 = doubled).</summary>
    public static int ResourceBonus(int resource, int good) => (resource, good) switch
    {
        (9 or 1 or 2, 0) => 2,
        (9, 4) => 2,
        (8, 4) => 3,
        (10, 5) => 2,
        (6, 6) => 3,
        (13, 6) => 2,
        (6, 7) => 1,
        (12, 7) => 2,
        (7, 8) => 3,
        (3, 3) or (4, 2) or (5, 1) => -1,
        _ => 0,
    };

    /// <summary>FUN_00041404: a 3×3 landscape preview, the yields with their modifiers, move cost and defence.</summary>
    private (string, string, int) Terrain(Surface s, int t)
    {
        var terrain = _c.Rules.Terrain[t];
        string name = _c.DisplayName(new PediaTopic(PediaCategory.Terrain, t));
        int y2 = Header(s, PediaCategory.Terrain, name);
        int cy = y2 + Small.Height + 2;

        bool hill = t is 27 or 28;
        bool water = t is 25 or 26;
        bool arctic = t == 24;
        bool forest = t is >= 8 and < 24;
        int code = hill ? 3 : t >= 24 ? t : t & 7;
        bool scrub = forest && code == 1;
        if (scrub) code = 0x11;
        int res = TerrainResource[t];

        Outline(s, 3, cy, 0x36, cy + 0x33, _c.Rules.Colors.C9);
        Outline(s, 4, cy + 1, 0x35, cy + 0x32, _c.Rules.Colors.C7);
        for (int r = 0; r < 3; r++)
        {
            int y = cy + r * 16 + 2;
            for (int c = 0; c < 3; c++)
            {
                int x = 5 + c * 16;
                int blend = PreviewBlend[r * 3 + c];
                s.DrawFrame(_c.Terrain.Frames[World.TerrainCodes.BaseFrame(code)], x, y);
                if (forest && !scrub) Sprite(s, _c.Phys, blend + 0x41, x, y);
                if (t == 28) Sprite(s, _c.Phys, blend + 0x31, x, y);
                if (t == 27) Sprite(s, _c.Phys, blend + 0x21, x, y);
                if (!hill && !water && !forest && !arctic)
                {
                    // 0x41702: plain land gets scrub (or forest) in the corners and a little hill below.
                    if (c != 1 && r != 1)
                    {
                        if (t == 1) s.DrawFrame(_c.Terrain.Frames[World.TerrainCodes.BaseFrame(0x11)], x, y);
                        else Sprite(s, _c.Phys, 0x41, x, y);
                    }
                    if (c == 1 && r == 2) Sprite(s, _c.Phys, 0x96, x, y);
                }
                if (!hill && !water && !arctic && c == 0)
                {
                    // 0x41784: a river along the left column.
                    if (r == 1) Sprite(s, _c.Phys, 0x17, x, y);
                    else if (r == 2) Sprite(s, _c.Phys, 0x1b, x, y);
                }
                if (!water && c == 2)
                {
                    // 0x417be: a road along the right column.
                    if (r == 0)
                    {
                        Sprite(s, _c.Phys, 0x53, x, y);
                        Sprite(s, _c.Phys, 0x56, x, y);
                    }
                    else if (r == 1)
                    {
                        Sprite(s, _c.Phys, 0x52, x, y);
                        Sprite(s, _c.Phys, 0x55, x, y);
                    }
                }
                if (c == 1 && r == 1 && res != -1) Sprite(s, _c.Phys, 0x5a + res, x, y);
            }
        }

        int d4 = cy;
        for (int j = 0; j < 9; j++)
        {
            int yield = terrain.Yields[j];
            if (yield <= 0) continue;
            Sprite(s, _c.Icons, 0x52 + j, 57, d4);
            int ty = d4 + 6;
            int v = yield + (j is 0 or 8 ? 1 : 0);
            if (j == 5) v *= 2;
            int x = Text(s, _c.Rules.Jobs[j].Name + ": " + v, 67, ty, C1);
            int mark = x;
            string improve = j <= 3 ? Misc(183) : j < 8 ? Misc(31) : Misc(185);
            x = Text(s, "    " + improve + "/" + Misc(184) + ": +" + (1 + (j == 5 ? 1 : 0) + (j == 4 ? 1 : 0)), x, ty, C0);
            int b = ResourceBonus(res, j);
            if (b != 0)
            {
                x = Text(s, " ", x, ty, C0);
                Sprite(s, _c.Phys, 0x5a + res, x, d4);
                x += 16;
                if (!_c.French) mark = x;
                string bonus = (res == 4 ? Misc(200) : _c.Rules.Resources[res].Name) + ": ";
                if (b < 0) bonus += "x2";
                else
                {
                    if (j == 5) b *= 2;
                    bonus += "+" + b;
                    if (j is 0 or 8) bonus += "/" + 2 * b;
                }
                x = Text(s, bonus, x, ty, C1);
            }
            string expert = "    " + Misc(4) + ": " + (j is 0 or 8 ? "+3" : "x2");
            if (_c.French)
            {
                Text(s, expert, x, ty, C0);
                d4 += 16;
            }
            else
            {
                Text(s, expert, mark, d4 + 13, C0);
                d4 += 20;
            }
        }
        Text(s, Misc(186) + ": " + terrain.MoveCost + "    " + Misc(187) + ": +" + terrain.DefenseBonus * 25 + "%", 57, d4 + 6, C0);
        int textY = Math.Max(d4 + 23, cy + 0x40);
        return ("TERRAIN" + t, name, textY);
    }

    // ---- Skill ---------------------------------------------------------------------------------

    /// <summary>FUN_00041d4e: the expert, the chain of buildings it works in and the good it makes.</summary>
    private (string, string, int) Skill(Surface s, int j)
    {
        var job = _c.Rules.Jobs[j];
        int y2 = Header(s, PediaCategory.Skill, job.Name);
        int cy = y2 + Small.Height + 2;
        // FUN_0004dc50 (0x78349): the first building where the job works, for jobs below 19.
        int b = j < 19 ? Logic.Colonies.ColonyTables.JobBuilding[j] : -1;
        int y0 = cy + 1 + (b < 0 ? 11 : 0);
        bool hadBuilding = b >= 0;
        int half = b >= 0 ? BuildingFrame(b).Height / 2 - 7 : 0;

        Sprite(s, _c.Icons, j == 27 ? 0x43 : 0x52 + j, 10, y0 + half);
        int e = Text(s, job.ExpertName, 24, y0 + half + 6, C1) + 24;
        int bx = e;
        int cargoX = b >= 0 ? -1 : e;
        int y = y0;
        while (b >= 0)
        {
            var f = BuildingFrame(b);
            half = f.Height / 2 - 7;
            s.DrawFrame(f, bx, y);
            int end = Text(s, _c.Rules.Buildings[b].Name, bx + f.Width + 3, y + half + 6, C1);
            if (cargoX < 0) cargoX = end + 24;
            y += f.Height + 4;
            b = _c.Rules.Buildings[b].Next;
        }
        if (j < 19)
        {
            int icon = j switch { 8 => 0x3a, 13 => 0x37, 16 => 0x39, 17 => 0x3f, _ => j + 0x17 };
            Sprite(s, _c.Icons, icon, cargoX, y0 + half + 2);
            int cargo = j switch { 13 => 16, 16 => 17, 17 => 18, _ => j };
            string goods = j == 8 ? Misc(177) : _c.Rules.Cargo[cargo].Name;
            Text(s, goods, cargoX + 16, y0 + half + 6, C1);
        }
        return ("JOB" + j, job.Name, y + (hadBuilding ? 4 : 20));
    }

    private SpriteFrame BuildingFrame(int b) => _c.Buildings.Frames[b];

    // ---- Building ------------------------------------------------------------------------------

    /// <summary>0x7831f (FUN_0004e620): the job working in each building (18/21 = none shown).</summary>
    private static readonly int[] BuildingJob =
    [
        21, 21, 21, 15, 15, 15, -1, -1, -1, 17, 17, 17, 18, 18, 18, -1, -1, -1, -1, -1, -1,
        11, 11, 11, 10, 10, 10, 9, 9, 9, 17, 17, 12, 12, 12, 13, 13, 16, 16, 14, 14, 14,
    ];

    /// <summary>FUN_00042112: the building picture, the expert working there, its product and the prerequisite.</summary>
    private (string, string, int) Building(Surface s, int b)
    {
        var building = _c.Rules.Buildings[b];
        int y2 = Header(s, PediaCategory.Building, building.Name);
        int cy = y2 + Small.Height + 14;
        int h, tx;
        if (b is 16 or 31)
        {
            h = 24;
            tx = 0;
        }
        else
        {
            var f = BuildingFrame(b == 17 ? 0x2e : b);
            s.DrawFrame(f, 10, cy);
            h = f.Height;
            tx = f.Width + 3;
        }
        int ny = cy + Math.Max(0, h / 2 - 7);
        int x = Text(s, building.Name, tx + 10, ny + 6, C1) + 24;
        int job = BuildingJob[b];
        if (job is 18 or 21) job = -1;
        if (job >= 0)
        {
            Sprite(s, _c.Icons, 0x52 + job, x, ny);
            x += 14;
            int x2 = Text(s, _c.Rules.Jobs[job].ExpertName, x, ny + 6, C1) + 24;
            var (icon, cargo) = job switch { 13 => (0x37, 16), 16 => (0x39, 17), 17 => (0x3f, 18), _ => (job + 0x17, job) };
            Sprite(s, _c.Icons, icon, x2, ny + 2);
            // 0x42390: the good's name is drawn at the page's top y, not beside its icon.
            Text(s, _c.Rules.Cargo[cargo].Name, x2 + 14, cy, C1);
        }
        int ty = cy + h + 12;
        if (building.Previous >= 0)
        {
            Text(s, Misc(188) + ": " + _c.Rules.Buildings[building.Previous].Name, 10, ty, C0);
            ty += 20;
        }
        return ("BUILDING" + b, building.Name, ty);
    }
}
