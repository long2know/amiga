using Colonization.Game.Engine;

namespace Colonization.Game.Rules;

/// <summary>
/// UI label tables read at the end of FUN_00033dbc from Labels&lt;LANG&gt;.txt and PediaSmall&lt;LANG&gt;.txt.
/// Every entry is a whole line (FUN_00010580).
/// </summary>
public sealed class GameLabels
{
    /// <summary>@INFO → 0x809ac..0x809b2 (unit info panel: "Moves:", "Locat:", "With:", "With:").</summary>
    public required IReadOnlyList<string> Info { get; init; }
    /// <summary>@MISC → 0x809b4[0xdd] (general UI words; indices are referenced directly by code).</summary>
    public required IReadOnlyList<string> Misc { get; init; }
    /// <summary>@ROUTE → 0x80692[9] (trade route editor).</summary>
    public required IReadOnlyList<string> Route { get; init; }
    /// <summary>@CMISC → 0x8064c..0x80650 (colony screen captions).</summary>
    public required IReadOnlyList<string> ColonyMisc { get; init; }
    /// <summary>@CTITLE → 0x80652[10] (colony screen titles/buttons).</summary>
    public required IReadOnlyList<string> ColonyTitle { get; init; }
    /// <summary>@CMESSAGE → 0x80666[0x13] (colony/Europe transfer messages).</summary>
    public required IReadOnlyList<string> ColonyMessage { get; init; }
    /// <summary>@EUROLABEL → 0x8068c..0x80690 (Europe buttons RECRUIT, PURCHASE, TRAIN).</summary>
    public required IReadOnlyList<string> EuropeLabel { get; init; }
    /// <summary>PediaSmall @MISCELLANEOUS: count line → 0x76cd8, entries → 0x80602[] (Colonizopedia topics).</summary>
    public required IReadOnlyList<string> PediaMiscellaneous { get; init; }

    public static GameLabels Load(GameAssets assets) => Parse(
        RulesTextReader.FromBytes(assets.Bytes($"Labels{assets.Language}.txt")),
        RulesTextReader.FromBytes(assets.Bytes($"PediaSmall{assets.Language}.txt")));

    public static GameLabels Parse(string labelsText, string pediaSmallText) =>
        Parse(new RulesTextReader(labelsText), new RulesTextReader(pediaSmallText));

    public static GameLabels Parse(RulesTextReader labels, RulesTextReader pediaSmall)
    {
        labels.Require("INFO", fromStart: true);
        var info = Lines(labels, 4);
        labels.Require("MISC");
        var misc = Lines(labels, 0xdd);
        labels.Require("ROUTE");
        var route = Lines(labels, 9);
        labels.Require("CMISC");
        var cmisc = Lines(labels, 3);
        labels.Require("CTITLE");
        var ctitle = Lines(labels, 10);
        labels.Require("CMESSAGE");
        var cmessage = Lines(labels, 0x13);
        labels.Require("EUROLABEL");
        var euro = Lines(labels, 3);

        pediaSmall.Require("MISCELLANEOUS", fromStart: true);
        int count = RulesTextReader.Atoi(pediaSmall.ReadLineString());
        var pedia = Lines(pediaSmall, Math.Max(0, count));

        return new GameLabels
        {
            Info = info, Misc = misc, Route = route, ColonyMisc = cmisc, ColonyTitle = ctitle,
            ColonyMessage = cmessage, EuropeLabel = euro, PediaMiscellaneous = pedia,
        };
    }

    private static string[] Lines(RulesTextReader r, int n)
    {
        var a = new string[n];
        for (int i = 0; i < n; i++) a[i] = r.ReadLineString();
        return a;
    }
}
