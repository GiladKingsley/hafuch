using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Hafuch;

/// <summary>
/// Text as people see it, one letter at a time. C# counts UTF-16 units, and .NET Framework splits newer emoji apart,
/// but one Backspace removes one visible character. The engine was written and tuned on these.
/// </summary>
public static class Characters
{
    const int Joiner = 0x200D;

    public static List<string> Of(string text)
    {
        var all = new List<string>(text.Length);
        int start = 0, previous = -1, flags = 0;
        bool pictured = false, joined = false, control = false;
        for (int i = 0; i < text.Length;)
        {
            int length = char.IsSurrogatePair(text, i) ? 2 : 1, now = length == 2 ? char.ConvertToUtf32(text, i) : text[i];
            bool flag = now is >= 0x1F1E6 and <= 0x1F1FF;
            if (i > 0)
            {
                bool together = previous == '\r' && now == '\n'
                    || !control && Extends(text, i, now)
                    || joined && IsPicture(text, i, now)
                    || flag && flags % 2 == 1;
                if (!together) { all.Add(text.Substring(start, i - start)); start = i; }
            }
            joined = now == Joiner && pictured;
            pictured = IsPicture(text, i, now) || pictured && Extends(text, i, now);
            flags = flag ? flags + 1 : 0;
            previous = now;
            control = IsControl(text, i, now);
            i += length;
        }
        if (start < text.Length) all.Add(text.Substring(start));
        return all;
    }

    public static int Count(string text) => Of(text).Count;

    // A visible character is what its first code point is, so the questions below look no further.
    public static bool IsSpace(string c) => char.IsWhiteSpace(c, 0);

    public static bool IsLetter(string c) => char.IsLetter(c, 0) || IsVowelPoint(c[0]) && char.GetUnicodeCategory(c[0]) == UnicodeCategory.NonSpacingMark
        || char.GetUnicodeCategory(c, 0) == UnicodeCategory.LetterNumber;

    public static bool IsNumber(string c) => char.IsNumber(c, 0);

    public static bool IsAsciiLetter(string c) => c.Length == 1 && c[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    public static bool IsHebrew(string c) => c.Any(u => u is >= '\u05D0' and <= '\u05EA');

    public static bool IsVowelPoint(char u) => u is >= '\u0591' and <= '\u05C7';

    /// Nothing attaches to these: line breaks, and the invisible marks that set text direction.
    static bool IsControl(string text, int at, int c) => c is not (Joiner or 0x200C or (>= 0xE0020 and <= 0xE007F))
        && CharUnicodeInfo.GetUnicodeCategory(text, at) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    /// Belongs to the character before it: accents, vowel points, skin tones, joiners.
    static bool Extends(string text, int at, int c) =>
        c is Joiner or 0x200C or (>= 0x1F3FB and <= 0x1F3FF) or (>= 0xE0020 and <= 0xE007F)
        || CharUnicodeInfo.GetUnicodeCategory(text, at) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;

    static bool IsPicture(string text, int at, int c) =>
        c is (>= 0x1F000 and <= 0x1FAFF and not (>= 0x1F1E6 and <= 0x1F1FF) and not (>= 0x1F3FB and <= 0x1F3FF)) or 0xA9 or 0xAE or 0x203C or 0x2049
        || c is >= 0x2122 and <= 0x3299 && CharUnicodeInfo.GetUnicodeCategory(text, at) is UnicodeCategory.OtherSymbol or UnicodeCategory.MathSymbol;
}
