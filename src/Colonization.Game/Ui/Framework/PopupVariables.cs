using System.Globalization;
using System.Text;

namespace Colonization.Game.Ui.Framework;

/// <summary>
/// The popup engine's substitution globals: %STRINGn buffers (DAT_0007a2f2 + 0x40·n, 64 bytes each),
/// %NUMBERn/%HEXn longs (DAT_0007a432[n]), the year (DAT_0007a466) and the player's country
/// (DAT_0007a474, named through FUN_0003d980).
/// </summary>
public sealed class PopupVariables
{
    public const int Slots = 10;
    public const int StringSize = 0x40;

    public string[] Strings { get; } = Enumerable.Repeat("", Slots).ToArray();
    public long[] Numbers { get; } = new long[Slots];
    public int Year { get; set; }

    /// <summary>Text for %COUNTRY (the original asks FUN_0003d980 for the current nation's name).</summary>
    public string Country { get; set; } = "";

    public PopupVariables SetString(int n, string value)
    {
        Strings[n] = value.Length >= StringSize ? value[..(StringSize - 1)] : value;
        return this;
    }

    public PopupVariables SetNumber(int n, long value)
    {
        Numbers[n] = value;
        return this;
    }

    public void Clear()
    {
        Array.Fill(Strings, "");
        Array.Clear(Numbers);
    }

    /// <summary>
    /// FUN_0001ca9c: expands %STRINGn, %NUMBERn, %HEXn (upper-case hex, zero-padded to 4 digits),
    /// %COUNTRY, %YEAR and %% in one line. n is read with atoi (leading digits) but the keyword is
    /// always skipped as keyword + one character; an unknown "%x" just drops the '%'.
    /// </summary>
    public string Substitute(string line)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (true)
        {
            int p = line.IndexOf('%', i);
            if (p < 0)
            {
                sb.Append(line, i, line.Length - i);
                break;
            }
            sb.Append(line, i, p - i);
            int a = p + 1;
            string rest = line[a..];
            if (rest.StartsWith("STRING", StringComparison.Ordinal))
            {
                int n = Atoi(rest, 6);
                if ((uint)n < Slots) sb.Append(Strings[n]);
                i = Math.Min(line.Length, a + 7);
            }
            else if (rest.StartsWith("NUMBER", StringComparison.Ordinal))
            {
                int n = Atoi(rest, 6);
                if ((uint)n < Slots) sb.Append(Numbers[n].ToString(CultureInfo.InvariantCulture));
                i = Math.Min(line.Length, a + 7);
            }
            else if (rest.StartsWith("HEX", StringComparison.Ordinal))
            {
                int n = Atoi(rest, 3);
                if ((uint)n < Slots) sb.Append(Numbers[n].ToString("X", CultureInfo.InvariantCulture).PadLeft(4, '0'));
                i = Math.Min(line.Length, a + 4);
            }
            else if (rest.StartsWith("COUNTRY", StringComparison.Ordinal))
            {
                sb.Append(Country);
                i = a + 7;
            }
            else if (rest.StartsWith("YEAR", StringComparison.Ordinal))
            {
                sb.Append(Year.ToString(CultureInfo.InvariantCulture));
                i = a + 4;
            }
            else if (rest.StartsWith('%'))
            {
                sb.Append('%');
                i = a + 1;
            }
            else i = a;
        }
        return sb.ToString();
    }

    private static int Atoi(string s, int from)
    {
        int n = 0, i = from;
        while (i < s.Length && char.IsAsciiDigit(s[i])) n = n * 10 + (s[i++] - '0');
        return n;
    }
}
