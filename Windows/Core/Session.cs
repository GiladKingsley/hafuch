using System;
using System.Collections.Generic;
using System.Linq;

namespace Hafuch;

/// <summary>A change to make in the text box: remove `Delete` from before the caret, type `Insert`, use `Lang` from now on.</summary>
/// <param name="Caps">What is being changed was typed with Caps Lock on. Left on, the next word would come out wrong again.</param>
public record struct Edit(string Delete, string Insert, Lang Lang, bool Caps = false);

/// <summary>Everything typed since the caret last jumped, and the logic for what a press of the shortcut does to it.</summary>
public sealed class Session(Layouts layouts, Model model)
{
    Layouts layouts = layouts;
    /// Part of a list of strokes: from `Start` up to, not including, `End`.
    readonly struct Span
    {
        public readonly int Start, End;
        public Span(int start, int end) => (Start, End) = (start, end);
    }

    const int Limit = 600;
    List<Stroke> strokes = [];
    /// What repeated presses go through. The last option is always the text as it was.
    List<List<Stroke>>? cycle;
    int cycleAt;
    /// The declined words that the option now showing flips.
    HashSet<string> forgiven = [];
    /// An automatic fix that is still the last thing that happened.
    (string Word, int At, Lang Lang)? justFixed;
    /// A word the user erased right after we fixed it, as it was typed, and where it stood.
    (string Word, int At)? erased;
    bool leaveAlone;
    readonly HashSet<string> declined = [];
    /// We already fixed something in this text, so the writer is not minding the layout.
    bool fixedBefore;
    /// Everything as it was before the last fix.
    string replaced = "";

    /// The layouts in use. What was typed on others is forgotten.
    public Layouts Layouts { get => layouts; set { layouts = value; Reset(); } }

    public IReadOnlyList<Stroke> Strokes => strokes;
    public string Text => Join(strokes);
    public bool IsEmpty => strokes.Count == 0;

    public void Reset() { strokes = []; EndCycle(); justFixed = null; erased = null; leaveAlone = false; fixedBefore = false; }

    /// Something else happened, so the next press starts over. What the last one flipped stays forgiven.
    void EndCycle() { cycle = null; forgiven = []; }

    /// What the last fix replaced outlives a reset, as a slow program may still be showing it. This is for when that is over.
    public void ForgetReplaced() => replaced = "";

    public void Type(int code, bool shift, bool caps, string shown, Lang current)
    {
        EndCycle(); justFixed = null;
        strokes.Add(layouts.Stroke(code, shift, caps, shown, IsEmpty ? current : strokes[strokes.Count - 1].Lang));
        if (strokes.Count > Limit) strokes.RemoveRange(0, strokes.Count - Limit);
    }

    public void Backspace()
    {
        EndCycle();
        while (strokes.Count > 0 && RemoveLast().Shown.Length == 0) { }
        NoteErased();
    }

    public void DeleteWord()
    {
        EndCycle();
        while (strokes.Count > 0 && strokes[strokes.Count - 1].IsSpace) RemoveLast();
        while (strokes.Count > 0 && !strokes[strokes.Count - 1].IsSpace) RemoveLast();
        NoteErased();
    }

    Stroke RemoveLast()
    {
        var last = strokes[strokes.Count - 1];
        strokes.RemoveAt(strokes.Count - 1);
        return last;
    }

    /// Erasing the whole word we fixed is usually a change of mind. Only typing it again says it should not have been fixed.
    void NoteErased() { if (justFixed is { } fix && strokes.Count <= fix.At) { erased = (fix.Word, fix.At); justFixed = null; } }

    /// Adopts text already in the box, for when we did not see it being typed.
    public void Load(string textBeforeCaret)
    {
        Reset();
        var all = Characters.Of(textBeforeCaret);
        strokes = layouts.Strokes(string.Concat(all.Skip(all.Count - Limit)));
    }

    /// First press: every word that looks wrong, wherever it is. Then, where they differ: only the end,
    /// everything typed in the last layout, and back to the original.
    public Edit? Press()
    {
        if (cycle == null)
        {
            if (LastRun() is not { } run) return null;
            var options = Different([Repaired(strokes, pressedAtEnd: true).Text, FlipFrom(SmartStart(run)), FlipFrom(run.Start)], Text);
            if (options.Count == 0) return null;
            (cycle, cycleAt) = ([.. options, strokes], -1);
        }
        return Advance();
    }

    /// A selection is fixed the same way. If nothing in it looks wrong, the user knows better: flip all of it.
    public Edit? Press(string selection)
    {
        Reset();
        var original = layouts.Strokes(selection);
        var everything = original.Select(s => layouts.Flip(s, s.Lang.Other())).ToList();
        var options = Different([Repaired(original, pressedAtEnd: false).Text, everything], selection);
        if (options.Count == 0) return null;
        strokes = options[0];
        (cycle, cycleAt) = ([.. options, original], 0);
        Forgive();
        return new Edit("", Text, strokes[strokes.Count - 1].Lang);
    }

    /// The options that would change the text, each once.
    static List<List<Stroke>> Different(List<List<Stroke>> all, string text)
    {
        var options = new List<List<Stroke>>();
        foreach (var option in all) if (Join(option) != text && !options.Any(o => o.SequenceEqual(option))) options.Add(option);
        return options;
    }

    /// How sure to be, in nats, before changing text nobody asked us to change, and once we have had to in this text.
    /// Higher leaves a lone wrong word standing until more follow; these wrongly change about one word in 650,000, and one in 80,000.
    const double Sure = 9, SureAgain = 7;

    /// <summary>A fix nobody asked for yet. Nothing changes until it is accepted.</summary>
    public sealed class Proposal
    {
        public readonly Edit Edit;
        /// What we know comes before the change. With nothing, there may be a word it belongs to that we did not see.
        public readonly string Before;
        /// What an app that has not caught up with the last fix still shows.
        public readonly string Replaced;
        internal readonly List<Stroke> Text;
        internal readonly (string Word, int At, Lang Lang) Fix;

        internal Proposal(Edit edit, string before, string replaced, List<Stroke> text, (string, int, Lang) fix) =>
            (Edit, Before, Replaced, Text, Fix) = (edit, before, replaced, text, fix);
    }

    /// For fixing as the user types: after each space, and when typing pauses. Null unless the newest word is almost
    /// certainly on the wrong layout. `paused` also judges a word with no space after it yet.
    public Proposal? AutomaticFix(bool paused)
    {
        if (leaveAlone || cycle != null) return null;
        // A word still being typed is not judged, but goes along with the one before it.
        int end = paused ? strokes.Count : Math.Max(strokes.FindLastIndex(s => s.IsSpace), 0);
        var judged = strokes.GetRange(0, end);
        var list = Words(judged, 0, end);
        if (list.Count == 0) return null;
        var last = list[list.Count - 1];
        if (HasForeignLetters(judged, last)) return null;
        string word = Join(judged.GetRange(last.Start, last.End - last.Start));
        var lang = judged[last.End - 1].Lang;
        var meant = Characters.Of(Reading(judged, last, lang.Other()));
        if (erased == (word, last.Start)) Decline(word);
        // Symbols and scraps of code are not worth a guess.
        int letters = meant.Count(Characters.IsLetter);
        if (letters <= 1 || letters * 2 < meant.Count || declined.Contains(word)) return null;
        var (text, lead) = Repaired(judged, pressedAtEnd: false, mistake: fixedBefore ? 1 : null);
        if (!(lead > (fixedBefore ? SureAgain : Sure))) return null;
        text.AddRange(strokes.Skip(end).Select(s => s.Lang == lang ? layouts.Flip(s, lang.Other()) : s));
        // Capitals can be typed on either layout, so there may be nothing to change but the keyboard.
        if (Join(text) == Text) return null;
        var edit = ChangeTo(text);
        var all = Characters.Of(Text);
        string before = string.Concat(all.Take(all.Count - Characters.Count(edit.Delete)));
        return new Proposal(edit, before, replaced, text, (word, last.Start, lang));
    }

    /// Takes a proposal made since the last key. The next press goes back to the original.
    public void Accept(Proposal fix)
    {
        (cycle, cycleAt, forgiven) = ([fix.Text, strokes], 0, []);
        replaced = Text;
        // A copy, as more will be typed onto it.
        strokes = [.. fix.Text];
        justFixed = fix.Fix;
        fixedBefore = true;
    }

    /// What the next press would do, when an automatic fix was the last thing to happen: take it back.
    public Edit? TakingBack => justFixed != null && cycle != null ? ChangeTo(cycle[(cycleAt + 1) % cycle.Count]) : null;

    /// The user took an automatic fix back: leave this text alone, and that word until they flip it themselves or we quit.
    /// Returns the layout they were on. Undoing their own flip only brings back what it made us forget.
    public Lang? DeclineFix()
    {
        declined.UnionWith(forgiven);
        if (justFixed is not { } fix) return null;
        Decline(fix.Word);
        return fix.Lang;
    }

    void Decline(string word)
    {
        declined.Add(word);
        justFixed = null;
        erased = null;
        fixedBefore = false;
        leaveAlone = true;
    }

    Edit Advance()
    {
        cycleAt = (cycleAt + 1) % cycle!.Count;
        // Having gone back to the original, they want it that way.
        leaveAlone = cycleAt == cycle.Count - 1;
        if (leaveAlone) DeclineFix();
        var edit = ChangeTo(cycle[cycleAt]);
        strokes = [.. cycle[cycleAt]];
        Forgive();
        return edit;
    }

    /// Flipping a word by hand says that fixing it is right after all, unless the next press turns it back.
    void Forgive()
    {
        var original = cycle![cycle.Count - 1];
        declined.UnionWith(forgiven);
        forgiven = [];
        foreach (var w in Words(original, 0, original.Count))
        {
            string word = Join(original.GetRange(w.Start, w.End - w.Start));
            if (word != Join(strokes.GetRange(w.Start, w.End - w.Start)) && declined.Contains(word)) forgiven.Add(word);
        }
        declined.ExceptWith(forgiven);
    }

    Edit ChangeTo(List<Stroke> next)
    {
        int same = 0;
        while (same < strokes.Count && same < next.Count && strokes[same] == next[same]) same++;
        return new Edit(Join(strokes.Skip(same)), Join(next.Skip(same)), next[next.Count - 1].Lang, strokes.Skip(same).Any(s => s.Caps && !s.IsSpace));
    }

    static string Join(IEnumerable<Stroke> s) => string.Concat(s.Select(k => k.Shown));

    /// What these keys spell in a language, whichever layout they were typed on.
    string Reading(List<Stroke> s, Span word, Lang lang) =>
        string.Concat(s.Skip(word.Start).Take(word.End - word.Start).Select(k => k.Literal ? k.Shown : layouts.Render(k.Code, k.Shift, k.Caps, lang)));

    List<Stroke> FlipFrom(int start) => strokes.Select((s, i) => i < start ? s : layouts.Flip(s, s.Lang.Other())).ToList();

    /// The trailing stretch typed in one layout. Having switched layouts on purpose is a hard boundary.
    Span? LastRun()
    {
        int last = strokes.FindLastIndex(s => !s.Literal && !s.IsSpace);
        if (last < 0) return null;
        var lang = strokes[last].Lang;
        int start = strokes.FindLastIndex(s => s.Lang != lang && !s.IsSpace) + 1;
        return start < strokes.Count ? new Span(start, strokes.Count) : null;
    }

    /// The most likely point where the layout started being wrong.
    int SmartStart(Span run)
    {
        var list = Words(strokes, run.Start, run.End);
        if (list.Count == 0) return run.Start;
        int best = list[list.Count - 1].Start;
        double bestScore = double.NegativeInfinity, score = 0;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            score += Clamp(Gain(strokes, list[i]), 9);
            // Being wrong from the very start is the usual accident.
            double total = i == 0 ? score + 3 : score;
            if (total > bestScore) (best, bestScore) = (i == 0 ? run.Start : list[i].Start, total);
        }
        return best;
    }

    static double Clamp(double value, double limit) => Math.Min(Math.Max(value, -limit), limit);

    // What it takes, in nats of evidence, to believe something unusual happened. Chosen on everyday accidents, not mixed-up extremes;
    // nearby values score about the same.
    /// The writer changed language between two words.
    const double ChangeCost = 2;
    /// A stretch of words was typed on the wrong layout.
    const double MistakeCost = 3;
    /// Someone pressing the shortcut has usually just noticed the word they are on.
    const double AtEnd = 2;

    /// Flips each word that was typed on the wrong layout. Words are judged together, not alone: the best
    /// overall reading wins, so a doubtful word follows its neighbours and correct ones are left as they are.
    /// `Lead` is how far ahead, in nats, the best reading with the last word flipped is of the best one without.
    (List<Stroke> Text, double Lead) Repaired(List<Stroke> s, bool pressedAtEnd, double? mistake = null)
    {
        double cost = mistake ?? MistakeCost;
        var list = Words(s, 0, s.Count).SelectMany(w => SameLayout(s, w)).ToList();
        if (list.Count == 0) return ([.. s], double.NegativeInfinity);
        // Two readings of every word, kept as typed (0) or flipped (1), and the best path through them.
        var readings = list.Select(word =>
        {
            var lang = s[word.Start].Lang;
            return new[] { (Lang: lang, Text: Reading(s, word, lang)), (Lang: lang.Other(), Text: Reading(s, word, lang.Other())) };
        }).ToList();
        // Evidence from the word before, when both would be in one language and only a space apart.
        double Link(int i, int before, int now)
        {
            var (a, b) = (readings[i - 1][before], readings[i][now]);
            return a.Lang == b.Lang && list[i - 1].End < list[i].Start ? model.Link(a.Text, b.Text, b.Lang) : 0;
        }
        double[] score = [0, -cost];
        var back = new List<int[]>();
        for (int i = 0; i < list.Count; i++)
        {
            double evidence = Clamp(Gain(s, list[i]), 25) + (pressedAtEnd && i == list.Count - 1 ? AtEnd : 0);
            if (i > 0)
            {
                bool sameLang = s[list[i].Start].Lang == s[list[i - 1].Start].Lang;
                double[] next = [0, 0];
                int[] from = [0, 0];
                for (int now = 0; now <= 1; now++)
                {
                    double From(int before) =>
                        score[before] - ((now == before) == sameLang ? 0 : ChangeCost) - (now == 1 && before == 0 ? cost : 0) + Link(i, before, now);
                    double kept = From(0), flipped = From(1);
                    from[now] = flipped > kept ? 1 : 0;
                    next[now] = flipped > kept ? flipped : kept;
                }
                back.Add(from);
                score = next;
            }
            score[1] += evidence;
        }
        int state = score[1] > score[0] ? 1 : 0;
        var text = new List<Stroke>(s);
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (state == 1)
            {
                // Spaces follow the word before them, so typing on continues in the right language.
                int end = i + 1 < list.Count ? list[i + 1].Start : s.Count;
                for (int k = list[i].Start; k < end; k++) text[k] = layouts.Flip(s[k], s[k].Lang.Other());
            }
            if (i > 0) state = back[i - 1][state];
        }
        return (text, score[1] - score[0]);
    }

    /// Splits a word where the layout changed inside it, as in a Hebrew prefix on an English name.
    static List<Span> SameLayout(List<Stroke> s, Span word)
    {
        var all = new List<Span>();
        int start = word.Start;
        for (int i = word.Start; i < word.End; i++) if (s[i].Lang != s[start].Lang) { all.Add(new Span(start, i)); start = i; }
        all.Add(new Span(start, word.End));
        return all;
    }

    /// Letters neither layout types, such as Russian or Arabic.
    static bool HasForeignLetters(List<Stroke> s, Span word)
    {
        for (int i = word.Start; i < word.End; i++) if (s[i].Literal && Characters.Of(s[i].Shown).Any(Characters.IsLetter)) return true;
        return false;
    }

    /// How much likelier these keys are in the other language, in nats.
    double Gain(List<Stroke> s, Span word)
    {
        if (HasForeignLetters(s, word)) return 0;
        var lang = s[word.Start].Lang;
        string here = Reading(s, word, lang), there = Reading(s, word, lang.Other());
        if (!Characters.Of(here).Any(Characters.IsLetter) && !Characters.Of(there).Any(Characters.IsLetter)) return 0;
        double gain = model.LogP(there, lang.Other()) - model.LogP(here, lang);
        // Spelling alone is weaker evidence than a word we know. Names and rare words land here.
        if (!model.Knows(there, lang.Other()) && !model.Knows(here, lang)) gain /= 2;
        // Hebrew has no capitals, so Shift+letter means English was intended.
        int capitals = 0;
        for (int i = word.Start; i < word.End; i++)
            if (s[i].Shift && !s[i].Literal && layouts.Render(s[i].Code, true, false, Lang.En) is { Length: > 0 } capital && Characters.IsLetter(capital)) capitals++;
        return gain + Math.Min(capitals, 2) * (lang == Lang.He ? 4 : -4);
    }

    static List<Span> Words(List<Stroke> s, int from, int to)
    {
        var all = new List<Span>();
        int start = -1;
        for (int i = from; i < to; i++)
        {
            if (!s[i].IsSpace) { if (start < 0) start = i; }
            else if (start >= 0) { all.Add(new Span(start, i)); start = -1; }
        }
        if (start >= 0) all.Add(new Span(start, to));
        return all;
    }
}
