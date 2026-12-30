using Colonization.Game.Engine;

namespace Colonization.Game.Rules;

/// <summary>
/// Colony.txt (not localized): per-nation colony name lists in sections @ENGLISH, @FRENCH, @SPANISH,
/// @DUTCH, each terminated by @STOP. Lines are "Name[,year]"; only the name field is used.
/// </summary>
public sealed class ColonyNames
{
    /// <summary>Section names indexed by nation (strings at 0x77cce, 0x77cd6, 0x77cde, 0x77ce6).</summary>
    public static readonly IReadOnlyList<string> SectionNames = ["ENGLISH", "FRENCH", "SPANISH", "DUTCH"];

    /// <summary>Default name when the section cannot be opened (string at 0x77ccc).</summary>
    public const string Fallback = "?";

    /// <summary>The buffer is cut to 23 characters (clr.b $17(a5)).</summary>
    public const int MaxLength = 23;

    /// <summary>Names per nation, in file order (first field of each line up to the '@' terminator).</summary>
    public IReadOnlyList<IReadOnlyList<string>> Names { get; }

    /// <summary>Optional founding years (second field), or null when absent. Not used by the game.</summary>
    public IReadOnlyList<IReadOnlyList<int?>> Years { get; }

    private ColonyNames(IReadOnlyList<IReadOnlyList<string>> names, IReadOnlyList<IReadOnlyList<int?>> years)
    {
        Names = names;
        Years = years;
    }

    public static ColonyNames Load(GameAssets assets) => Parse(RulesTextReader.FromBytes(assets.Bytes("Colony.txt")));

    public static ColonyNames Parse(string text) => Parse(new RulesTextReader(text));

    public static ColonyNames Parse(RulesTextReader r)
    {
        var names = new List<IReadOnlyList<string>>();
        var years = new List<IReadOnlyList<int?>>();
        foreach (var section in SectionNames)
        {
            var n = new List<string>();
            var y = new List<int?>();
            if (r.Open(section))
            {
                for (string? line = r.ReadLine(); line != null; line = r.ReadLine())
                {
                    string name = r.Field();
                    if (name.StartsWith('@')) break;
                    string year = r.Field();
                    n.Add(name);
                    y.Add(year.Length > 0 ? RulesTextReader.Atoi(year) : null);
                }
            }
            names.Add(n);
            years.Add(y);
        }
        return new ColonyNames(names, years);
    }

    /// <summary>
    /// hunk62_start (0x36e68): name for the next colony of <paramref name="nation"/>.
    /// <paramref name="usedCount"/> is the nation's colony-name counter (nation struct 0x7a4ea + n*0x34 + 0x32);
    /// it is incremented only when the list still had a name at that index. When the list is exhausted the
    /// first name is returned and the counter is left unchanged; nations &gt; 3 get "?".
    /// </summary>
    public string Next(int nation, ref short usedCount)
    {
        if (nation < 0 || nation >= Names.Count) return Fallback;
        if (usedCount < 0)
        {
            usedCount++;
            return Fallback;
        }
        var list = Names[nation];
        if (list.Count == 0) return Fallback;
        string result = list[0];
        if (usedCount >= list.Count) return result;
        result = list[usedCount];
        if (result.Length > MaxLength) result = result[..MaxLength];
        usedCount++;
        return result;
    }
}
