using System.Text;
using System.Text.RegularExpressions;
using Colonization.Formats.IO;

namespace Colonization.Formats.Text;

public sealed record CatalogEntry(string Name, int Offset);

/// <summary>
/// ".cat" index (RNC-packed) for a same-named ".txt": repeated { u8 nameLength; char name[n]; u32 offset }
/// where offset points just past the "@NAME\n" line in the text file.
/// </summary>
public static class TextCatalog
{
    public static IReadOnlyList<CatalogEntry> Parse(ReadOnlySpan<byte> d)
    {
        var list = new List<CatalogEntry>();
        int p = 0;
        while (p < d.Length && d[p] != 0)
        {
            int n = d[p];
            if (p + 1 + n + 4 > d.Length) break;
            string name = Encoding.Latin1.GetString(d.Slice(p + 1, n));
            list.Add(new CatalogEntry(name, (int)BigEndian.U32(d, p + 1 + n)));
            p += 1 + n + 4;
        }
        return list;
    }
}

public sealed record TextSection(string Name, IReadOnlyDictionary<string, string> Directives, string Body);

/// <summary>
/// Game script text (ISO-8859-1). Sections start with a line "@NAME"; following "@key=value" lines are
/// directives (e.g. @width=300); the body uses ^ for centred lines, {..} highlight and %STRINGn/%NUMBERn tokens.
/// </summary>
public static partial class GameText
{
    public static readonly Encoding Encoding = Encoding.Latin1;

    [GeneratedRegex(@"^@([^=\s]+)\s*$")]
    private static partial Regex SectionHeader();

    [GeneratedRegex(@"^@(\w+)=(.*)$")]
    private static partial Regex Directive();

    public static string Decode(ReadOnlySpan<byte> d) => Encoding.GetString(d).Replace("\r\n", "\n");

    public static IReadOnlyList<TextSection> ParseSections(string text)
    {
        var result = new List<TextSection>();
        string? name = null;
        var dirs = new Dictionary<string, string>();
        var body = new StringBuilder();
        bool inDirectives = false;

        void Flush()
        {
            if (name != null) result.Add(new TextSection(name, new Dictionary<string, string>(dirs), body.ToString().TrimEnd('\n')));
            dirs.Clear();
            body.Clear();
        }

        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith(';') && name == null) continue; // file-level comment
            var h = SectionHeader().Match(line);
            if (h.Success)
            {
                Flush();
                name = h.Groups[1].Value;
                inDirectives = true;
                continue;
            }
            if (name == null) continue;
            var d = Directive().Match(line);
            if (inDirectives && d.Success)
            {
                dirs[d.Groups[1].Value] = d.Groups[2].Value;
                continue;
            }
            inDirectives = false;
            body.Append(line).Append('\n');
        }
        Flush();
        return result;
    }
}
