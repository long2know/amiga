using Colonization.Formats.Text;

namespace Colonization.Game.Rules;

/// <summary>
/// Faithful port of the original line/field tokenizer in hunk00 used by every data-text loader.
/// <list type="bullet">
/// <item>FUN_000102fc(file, section): opens <c>file</c> (null = keep the current file and continue from the
/// current position) and scans forward for a line equal to "@section"; on failure the file is closed.</item>
/// <item>FUN_000104b0: reads the next line, strips CR/LF (FUN_00015b54), trims blanks (FUN_00015c0a)
/// and replaces every '_' with ' '. Comments (';') are <b>not</b> stripped: trailing "; text" simply
/// ends up in the last field, where atoi/bit parsing ignores it.</item>
/// <item>FUN_0001051a: next comma-separated field (trimmed).</item>
/// <item>FUN_0001055c: next field through atoi (FUN_000135ea).</item>
/// <item>FUN_000105a2: next field as a '0'/'1' bit string, MSB first.</item>
/// <item>FUN_000105d4(file, section, n): reads the n-th line of a section.</item>
/// </list>
/// </summary>
public sealed class RulesTextReader
{
    private readonly string[] _lines;
    private int _pos;
    private string _line = "";
    private int _cursor;

    public RulesTextReader(string text)
    {
        _lines = text.Replace("\r\n", "\n").Split('\n');
    }

    public static RulesTextReader FromBytes(ReadOnlySpan<byte> data) => new(GameText.Decode(data));

    /// <summary>Rewinds to the start of the file (the original re-opens it).</summary>
    public void Rewind() => _pos = 0;

    /// <summary>FUN_000102fc: scans forward from the current position for "@name". Returns false if absent.</summary>
    public bool Seek(string name)
    {
        string header = "@" + name;
        for (int i = _pos; i < _lines.Length; i++)
        {
            if (Trim(_lines[i]) == header)
            {
                _pos = i + 1;
                _line = "";
                _cursor = 0;
                return true;
            }
        }
        _pos = _lines.Length;
        return false;
    }

    /// <summary>Opens the section from the top of the file (FUN_000102fc with a file name).</summary>
    public bool Open(string name)
    {
        Rewind();
        return Seek(name);
    }

    /// <summary>Opens a section or throws.</summary>
    public void Require(string name, bool fromStart = false)
    {
        if (!(fromStart ? Open(name) : Seek(name))) throw new InvalidDataException($"Section @{name} not found.");
    }

    /// <summary>FUN_000104b0: next line (null at end of file). Also resets the field cursor.</summary>
    public string? ReadLine()
    {
        if (_pos >= _lines.Length)
        {
            _line = "";
            _cursor = 0;
            return null;
        }
        _line = Trim(_lines[_pos++]).Replace('_', ' ');
        _cursor = 0;
        return _line;
    }

    /// <summary>FUN_00010580: the whole next line as a string ("" at end of file).</summary>
    public string ReadLineString() => ReadLine() ?? "";

    /// <summary>FUN_0001051a: next comma-separated field of the current line.</summary>
    public string Field()
    {
        int start = _cursor;
        while (_cursor < _line.Length && _line[_cursor] != ',') _cursor++;
        string f = _line[start.._cursor];
        if (_cursor < _line.Length) _cursor++;
        return Trim(f);
    }

    /// <summary>FUN_0001055c: next field through C atoi.</summary>
    public int Int() => Atoi(Field());

    /// <summary>FUN_0001055c stored into a signed byte (the usual destination width).</summary>
    public sbyte SByte() => unchecked((sbyte)Int());

    /// <summary>FUN_000105a2: next field as a bit string ('0'/'1' characters, leftmost = bit 7 for 8 digits).</summary>
    public byte Bits()
    {
        int v = 0;
        foreach (char c in Field())
        {
            if (c != '0' && c != '1') break;
            v = (v << 1) | (c == '1' ? 1 : 0);
        }
        return unchecked((byte)v);
    }

    /// <summary>FUN_000105d4: the n-th (0-based) line of a section, or null.</summary>
    public string? SectionLine(string section, int index)
    {
        if (!Open(section)) return null;
        string? line = null;
        for (int i = 0; i <= index; i++) line = ReadLine();
        return line;
    }

    /// <summary>C runtime atoi (FUN_000135ea): leading blanks, optional sign, decimal digits.</summary>
    public static int Atoi(string s)
    {
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        int v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') v = unchecked(v * 10 + (s[i++] - '0'));
        return neg ? -v : v;
    }

    private static string Trim(string s) => s.Trim(' ', '\t', '\r', '\n');
}
