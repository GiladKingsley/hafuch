using System.Collections.Generic;
using System.Linq;

namespace Hafuch;

public enum Lang { En, He }

public static class Langs
{
    public static Lang Other(this Lang lang) => lang == Lang.En ? Lang.He : Lang.En;
}

/// <summary>
/// One physical key press. Keeping the key instead of the character is what makes flipping lossless:
/// Shift+H on the Hebrew layout does not print a Hebrew letter, but we still know it was a capital H.
/// </summary>
/// <param name="Code">The scan code: where the key is, whatever is printed on it.</param>
/// <param name="Shown">What this key put on screen.</param>
/// <param name="Literal">Not reachable from both layouts (emoji, AltGr characters); passes through a flip untouched.</param>
public record struct Stroke(int Code, Lang Lang, string Shown, bool Shift = false, bool Caps = false, bool Literal = false)
{
    public readonly bool IsSpace => Shown.Length > 0 && Characters.Of(Shown).All(Characters.IsSpace);
}

/// <summary>What one key prints on each layout, plain and with Shift.</summary>
public sealed class Key(int scan, string en, string enShift, string he, string heShift)
{
    public readonly int Scan = scan;
    public readonly string En = en, EnShift = enShift, He = he, HeShift = heShift;
}

/// <summary>An English and a Hebrew layout. Where the tables come from is up to the caller; see Installed.cs for the user's own.</summary>
public sealed class Layouts
{
    readonly Dictionary<int, Key> keys = [];
    readonly Dictionary<string, (int Code, bool Shift)> en, he;

    public Layouts(IReadOnlyList<Key> list)
    {
        foreach (var key in list) keys[key.Scan] = key;
        en = Reverse(list.Select(k => (k.Scan, k.En, k.EnShift)).ToList());
        he = Reverse(list.Select(k => (k.Scan, k.He, k.HeShift)).ToList());
    }

    static Dictionary<string, (int, bool)> Reverse(List<(int Scan, string Plain, string Shifted)> list)
    {
        var reverse = new Dictionary<string, (int, bool)>();
        foreach (var k in list) if (Characters.Count(k.Shifted) == 1 && !reverse.ContainsKey(k.Shifted)) reverse[k.Shifted] = (k.Scan, true);
        // Unshifted keys win when a character can be typed both ways.
        foreach (var k in list) if (Characters.Count(k.Plain) == 1) reverse[k.Plain] = (k.Scan, false);
        return reverse;
    }

    /// What the key means in a language, as someone typing that language would intend it.
    public string Render(int code, bool shift, bool caps, Lang lang)
    {
        if (!keys.TryGetValue(code, out var key)) return "";
        bool isLetter = Characters.Count(key.EnShift) == 1 && Characters.IsLetter(key.EnShift);
        // Hebrew has no capitals, so Shift+letter is just the letter.
        return lang == Lang.En ? shift || caps && isLetter ? key.EnShift : key.En : shift && !isLetter ? key.HeShift : key.He;
    }

    /// What the key literally prints on a layout, oddities included.
    public string Printed(int code, bool shift, Lang lang) =>
        !keys.TryGetValue(code, out var key) ? "" : lang == Lang.En ? shift ? key.EnShift : key.En : shift ? key.HeShift : key.He;

    public Stroke Flip(Stroke s, Lang lang) => s.Literal || s.Lang == lang ? s : s with { Lang = lang, Shown = Render(s.Code, s.Shift, s.Caps, lang) };

    /// Records a live key press. The character itself reveals the layout; keys that print the same
    /// in both (space, digits) take the language of what came before.
    public Stroke Stroke(int code, bool shift, bool caps, string shown, Lang fallback)
    {
        bool isEn = shown == Render(code, shift, caps, Lang.En), isHe = shown == Printed(code, shift, Lang.He);
        if (isEn) return new Stroke(code, isHe ? fallback : Lang.En, shown, shift, caps);
        if (isHe) return new Stroke(code, Lang.He, shown, shift);
        // Caps Lock turns the letters of a layout over: on Hebrew it types capital English letters, and with Shift, Hebrew ones.
        // On English, Shift with Caps Lock types small letters.
        if (caps && keys.TryGetValue(code, out var key) && (shown == key.En || shown == key.He)) return new Stroke(code, shown == key.En ? Lang.En : Lang.He, shown);
        return new Stroke(code, fallback, shown, Literal: true);
    }

    /// Rebuilds key presses from text we did not see being typed.
    public List<Stroke> Strokes(string text)
    {
        var words = new List<List<string>>();
        foreach (string c in Characters.Of(text))
        {
            if (words.Count > 0 && Characters.IsSpace(words[words.Count - 1][0]) == Characters.IsSpace(c)) words[words.Count - 1].Add(c);
            else words.Add([c]);
        }
        var langs = words.Select(word =>
        {
            int hebrew = word.Count(Characters.IsHebrew), english = word.Count(Characters.IsAsciiLetter);
            return hebrew + english == 0 ? (Lang?)null : hebrew >= english ? Lang.He : Lang.En;
        }).ToList();
        var current = langs.FirstOrDefault(l => l != null) ?? Lang.En;
        var strokes = new List<Stroke>();
        for (int i = 0; i < words.Count; i++)
        {
            current = langs[i] ?? current;
            foreach (string c in words[i])
            {
                var lang = Characters.IsHebrew(c) ? Lang.He : Characters.IsAsciiLetter(c) ? Lang.En : current;
                strokes.Add((lang == Lang.En ? en : he).TryGetValue(c, out var key) ? new Stroke(key.Code, lang, c, key.Shift) : new Stroke(0, lang, c, Literal: true));
            }
        }
        return strokes;
    }
}
