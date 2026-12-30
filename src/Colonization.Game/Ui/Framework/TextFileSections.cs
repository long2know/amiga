namespace Colonization.Game.Ui.Framework;

/// <summary>
/// Line reader for the game's "@SECTION" text files (GameENG.txt, MenuENG.txt, …), following the
/// original reader: FUN_000102fc opens the file and scans for a line equal to "@" + upper-cased name;
/// FUN_000104b0 then returns the following lines one by one. Each line is read with an 80-byte
/// fgets buffer (FUN_00011e58, so longer lines are split), cut at CR/LF (FUN_00015b54), trimmed of
/// spaces/tabs at both ends (FUN_00015c0a/FUN_00015bce), and every '_' becomes a space (FUN_000104b0).
/// </summary>
public sealed class TextFileSections
{
    private const int LineBuffer = 0x50;
    private readonly List<string> _lines = [];
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    public TextFileSections(string text)
    {
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            // fgets(buf, 0x50): at most 79 characters per read.
            string rest = raw;
            do
            {
                string part = rest.Length > LineBuffer - 1 ? rest[..(LineBuffer - 1)] : rest;
                rest = rest[part.Length..];
                _lines.Add(part.Trim(' ', '\t', '\r'));
            } while (rest.Length > 0);
        }
        for (int i = 0; i < _lines.Count; i++)
            if (_lines[i].StartsWith('@')) _index.TryAdd(_lines[i], i);
    }

    public bool Contains(string name) => _index.ContainsKey("@" + name.ToUpperInvariant());

    /// <summary>All section names (without '@').</summary>
    public IEnumerable<string> Names => _index.Keys.Select(k => k[1..]);

    /// <summary>
    /// The lines after "@NAME" to end of file (the caller decides where the section ends), with '_'
    /// replaced by spaces; null if the section does not exist.
    /// </summary>
    public IEnumerable<string>? Section(string name)
    {
        if (!_index.TryGetValue("@" + name.ToUpperInvariant(), out int start)) return null;
        return Enumerate(start + 1);
    }

    private IEnumerable<string> Enumerate(int from)
    {
        for (int i = from; i < _lines.Count; i++) yield return _lines[i].Replace('_', ' ');
    }
}
