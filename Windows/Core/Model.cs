using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Hafuch;

/// <summary>
/// Scores how plausible text is in each language: common words, letter trigrams, and which words go together.
/// Tools/train.py writes the file and describes its layout. It is read in place, never unpacked.
/// </summary>
public sealed class Model
{
    /// Sorted hashes followed by one byte of value for each.
    readonly struct Lookup(byte[] data, int start, int count)
    {
        public byte? Find(string text)
        {
            uint hash = 0x811C9DC5;
            foreach (byte b in Encoding.UTF8.GetBytes(text)) hash = unchecked((hash ^ b) * 0x01000193);
            int low = 0, high = count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                uint found = BitConverter.ToUInt32(data, start + middle * 4);
                if (found == hash) return data[start + count * 4 + middle];
                if (found < hash) low = middle + 1; else high = middle;
            }
            return null;
        }
    }

    sealed class Table(Dictionary<string, int> index, int trigrams, Lookup words, Lookup links)
    {
        public readonly Dictionary<string, int> Index = index;
        public readonly int Size = index.Count, Trigrams = trigrams;
        public readonly Lookup Words = words, Links = links;
    }

    static readonly char[] Edge = "',./;-!?():#\"[]{}0123456789".ToCharArray();
    readonly byte[] data;
    readonly Table en, he;

    public Model(byte[] data)
    {
        this.data = data;
        int at = 0;
        en = Read(ref at);
        he = Read(ref at);
    }

    Table Read(ref int at)
    {
        if (data.Length < at + 16) throw new InvalidDataException();
        int[] sizes = new int[4];
        for (int i = 0; i < 4; i++) sizes[i] = checked((int)BitConverter.ToUInt32(data, at + i * 4));
        int letters = at + 16, trigrams = letters + sizes[0], words = trigrams + sizes[1], links = words + sizes[2] * 5;
        at = links + sizes[3] * 5;
        if (data.Length < at) throw new InvalidDataException();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string c in Characters.Of(Encoding.UTF8.GetString(data, letters, sizes[0]))) index.Add(c, index.Count);
        if (sizes[1] != index.Count * index.Count * index.Count) throw new InvalidDataException();
        return new Table(index, trigrams, new Lookup(data, words, sizes[2]), new Lookup(data, links, sizes[3]));
    }

    Table For(Lang lang) => lang == Lang.En ? en : he;

    /// Natural-log probability of the word being written in this language.
    public double LogP(string word, Lang lang)
    {
        var t = For(lang);
        string text = Normalise(word);
        var letters = Characters.Of(text);
        int a = 0, b = 0, cost = 0;
        for (int i = 0; i <= letters.Count; i++)
        {
            int c = i == letters.Count ? 1 : t.Index.TryGetValue(letters[i], out int known) ? known : Characters.IsNumber(letters[i]) ? 3 : 2;
            cost += data[t.Trigrams + (a * t.Size + b) * t.Size + c];
            (a, b) = (b, c);
        }
        double spelled = -(double)cost / 16;
        string core = text.Trim(Edge);
        if (t.Words.Find(core) is not byte value) return spelled + Math.Log(0.5);
        // Nobody starts a word with a comma, but ת is on the comma key, so ",cut" must not pass for "cut".
        bool oddStart = text.Length > 0 && text[0] is ',' or ';';
        double listed = -(double)value / 16 - 3 * (double)(letters.Count - Characters.Count(core)) - (oddStart ? 9 : 0);
        double top = Math.Max(spelled, listed);
        return top + Math.Log(0.5 * (Math.Exp(spelled - top) + Math.Exp(listed - top)));
    }

    public bool Knows(string word, Lang lang) => For(lang).Words.Find(Core(word)) != null;

    /// How much likelier than chance, in nats, these words are to stand side by side. Zero when we cannot tell.
    /// This settles words that are real in both languages: "do" and גם are the same keys, but only one goes before "you".
    public double Link(string a, string b, Lang lang) =>
        For(lang).Links.Find(Core(a) + " " + Core(b)) is byte value ? unchecked((sbyte)value) / 16.0 : 0;

    static string Core(string word) => Normalise(word).Trim(Edge);

    static string Normalise(string s)
    {
        var text = new StringBuilder(s.Length);
        foreach (char u in s.ToLowerInvariant())
        {
            switch (u)
            {
                case '׳' or '’' or '‘': text.Append('\''); break;
                case '״' or '“' or '”': text.Append('"'); break;
                case '־' or '–': text.Append('-'); break;
                case '…': text.Append('.'); break;
                default: if (!Characters.IsVowelPoint(u)) text.Append(u); break;
            }
        }
        return text.ToString();
    }
}
