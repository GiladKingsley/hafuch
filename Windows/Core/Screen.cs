using System;
using System.Collections.Generic;
using System.Linq;

namespace Hafuch;

/// <summary>
/// How many backspaces remove what was typed. The app may have autocorrected it, so trust the screen
/// when it is readable and recognisably the same text, and the keys otherwise.
/// </summary>
public static class Screen
{
    public static int DeletionCount(string typed, string? onScreen) => (onScreen == null ? null : FoundCount(typed, onScreen)) ?? Backspaces(Characters.Of(typed));

    /// The same, or null when the screen does not end with anything like what was typed. `earlier` is what we know came before it,
    /// and `replaced` is what stood there until a moment ago.
    public static int? FoundCount(string typed, string onScreen, string earlier = "", string replaced = "")
    {
        List<string> keys = Characters.Of(typed), screen = Characters.Of(onScreen);
        if (keys.Count == 0 || EndsWith(screen, keys, 0, keys.Count)) return Backspaces(keys);
        // Everything but the last few keys: a slow app, which will have caught up by the time our backspaces reach it.
        for (int late = 1; late < keys.Count; late++) if (EndsWith(screen, keys, 0, keys.Count - late)) return Backspaces(keys);
        // Some are further behind than that, browsers above all, and still show the words before.
        foreach (var known in new[] { Characters.Of(earlier + typed), Characters.Of(replaced) })
        {
            for (int late = 0; late < 40 && late < known.Count; late++)
            {
                int seen = known.Count - late;
                if (screen.Count == seen && EndsWith(screen, known, 0, seen) || seen > 5 && EndsWith(screen, known, Math.Max(seen - 12, 0), seen)) return Backspaces(keys);
            }
        }
        if (screen.Count == 0 || Characters.IsSpace(screen[screen.Count - 1]) != Characters.IsSpace(keys[keys.Count - 1])) return null;
        int wanted = keys.Where((c, i) => !Characters.IsSpace(c) && (i == 0 || Characters.IsSpace(keys[i - 1]))).Count();
        if (wanted == 0) return null;
        int count = 0, words = 0;
        bool inWord = false;
        for (int i = screen.Count - 1; i >= 0; i--)
        {
            if (Characters.IsSpace(screen[i]))
            {
                if (inWord && words == wanted) break;
                inWord = false;
            }
            else if (!inWord) { inWord = true; words++; }
            count++;
        }
        var tail = screen.GetRange(screen.Count - count, count);
        return words == wanted && Distance(keys, tail) * 5 <= Math.Max(keys.Count, tail.Count) * 3 ? Backspaces(tail) : null;
    }

    /// Whether the screen ends with this part of `text`.
    static bool EndsWith(List<string> screen, List<string> text, int from, int to)
    {
        int shift = screen.Count - to;
        if (shift + from < 0) return false;
        for (int i = to - 1; i >= from; i--) if (screen[shift + i] != text[i]) return false;
        return true;
    }

    /// One per visible character, plus one per Hebrew vowel point or shin dot: text boxes remove those separately.
    static int Backspaces(List<string> text) => text.Sum(c => 1 + c.Skip(1).Count(Characters.IsVowelPoint));

    static int Distance(List<string> a, List<string> b)
    {
        int[] row = Enumerable.Range(0, b.Count + 1).ToArray();
        for (int i = 0; i < a.Count; i++)
        {
            int diagonal = row[0];
            row[0] = i + 1;
            for (int j = 0; j < b.Count; j++)
            {
                int next = Math.Min(Math.Min(row[j] + 1, row[j + 1] + 1), diagonal + (a[i] == b[j] ? 0 : 1));
                diagonal = row[j + 1];
                row[j + 1] = next;
            }
        }
        return row[b.Count];
    }
}
