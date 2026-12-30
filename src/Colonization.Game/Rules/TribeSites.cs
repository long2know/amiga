using Colonization.Game.Engine;

namespace Colonization.Game.Rules;

/// <summary>
/// Tribe.txt (not localized): fixed native settlement sites for the "America" map, one section per tribe
/// (@0 .. @7, opened with sprintf("%d") in hunk91_start, 0x5bd38). Each line is "x,y"; reading stops at the
/// first line whose x is &lt; 1 (the "@STOP" line parses as 0).
/// <para>
/// hunk91_start places each settlement at (x + Random(-1,1) + Random(-1,1), y + Random(-1,1) + Random(-1,1)),
/// retrying up to 100 times while the square is unsuitable; the first settlement placed for a tribe gets the
/// capital flag (settlement +3 |= 4).
/// </para>
/// </summary>
public sealed class TribeSites
{
    /// <summary>Base coordinates per tribe index 0..7.</summary>
    public IReadOnlyList<IReadOnlyList<(int X, int Y)>> Sites { get; }

    private TribeSites(IReadOnlyList<IReadOnlyList<(int X, int Y)>> sites) => Sites = sites;

    public static TribeSites Load(GameAssets assets) => Parse(RulesTextReader.FromBytes(assets.Bytes("Tribe.txt")));

    public static TribeSites Parse(string text) => Parse(new RulesTextReader(text));

    public static TribeSites Parse(RulesTextReader r)
    {
        var all = new List<IReadOnlyList<(int, int)>>();
        for (int tribe = 0; tribe < GameRules.TribeCount; tribe++)
        {
            var list = new List<(int, int)>();
            if (r.Open(tribe.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                while (r.ReadLine() != null)
                {
                    int x = r.Int();
                    int y = r.Int();
                    if (x < 1) break;
                    list.Add((x, y));
                }
            }
            all.Add(list);
        }
        return new TribeSites(all);
    }
}
