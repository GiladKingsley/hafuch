using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Hafuch;

/// <summary>A key, alone or together with others, that the user picked as the shortcut.</summary>
public sealed record Combination
{
    readonly Keys key;
    /// Left and right are the same here.
    readonly Held with;

    public Combination(Keys key, Held held) => (this.key, with) = (key, new[] { Held.Ctrl, Held.Alt, Held.Shift, Held.Win }.Where(h => (held & h) != 0).Aggregate(Held.None, (all, h) => all | h));

    /// Keys that type nothing, which is why they will do on their own.
    static readonly Dictionary<Keys, string> Alone = Enumerable.Range(0, 24).ToDictionary(i => Keys.F1 + i, i => "F" + (i + 1))
        .Append(new(Keys.Pause, "Pause")).Append(new(Keys.Scroll, "Scroll Lock")).ToDictionary(k => k.Key, k => k.Value);
    /// Numbered alike on every layout, unlike punctuation.
    static readonly Dictionary<Keys, string> Typing = Enumerable.Range(0, 26).Select(i => Keys.A + i).Concat(Enumerable.Range(0, 10).Select(i => Keys.D0 + i)).ToDictionary(k => k, k => ((char)k).ToString());

    /// Right Alt is AltGr, which types ₪ and the like, and to Windows that is the same as Ctrl+Alt.
    public bool Matches(KeyEvent e) => e.Key == key && !e.Has(Held.RightAlt) && new Combination(e.Key, e.Held) == this;

    /// Where these keys are, given where the ones to hold are.
    public IEnumerable<int> Codes(int ctrl, int alt, int shift, int win)
    {
        foreach (var (held, code) in new[] { (Held.Ctrl, ctrl), (Held.Alt, alt), (Held.Shift, shift), (Held.Win, win) }) if ((with & held) != 0) yield return code;
        yield return (int)MapVirtualKey((uint)key, 0);
    }

    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint kind);

    /// Not what types a letter, nor what we and everyone else need for something else.
    public bool IsUsable => Alone.ContainsKey(key) ? key != Keys.F4 || (with & Held.Alt) == 0
        : Typing.ContainsKey(key) && (with & ~Held.Shift) != 0 && !(with == Held.Ctrl && (key is Keys.A or Keys.C or Keys.V or Keys.X or Keys.Y or Keys.Z));

    static readonly (Held Held, string Name)[] Names = [(Held.Win, "Win"), (Held.Ctrl, "Ctrl"), (Held.Alt, "Alt"), (Held.Shift, "Shift")];

    public override string ToString() => string.Join("+", Names.Where(n => (with & n.Held) != 0).Select(n => n.Name)
        .Append(Alone.TryGetValue(key, out string name) || Typing.TryGetValue(key, out name) ? name : key.ToString()));

    /// The opposite of `ToString`, or null when it is nothing we would have written.
    public static Combination? Parse(string text)
    {
        string[] parts = text.Split('+');
        var key = Alone.Concat(Typing).FirstOrDefault(k => k.Value == parts[parts.Length - 1]).Key;
        var found = new Combination(key, Names.Where(n => parts.Contains(n.Name)).Aggregate(Held.None, (all, n) => all | n.Held));
        return found.IsUsable && found.ToString() == text ? found : null;
    }
}

/// <summary>
/// Sticky Keys is for pressing Shift, Ctrl or Alt and then another key, rather than both at once. Windows offers it to whoever taps
/// Shift five times, and our shortcut pressed three times is six.
/// </summary>
public static class StickyKeys
{
    const int InUse = 1, Offered = 4;

    /// Tapping Shift or Ctrl now means holding it down.
    public static bool On => (Now().Flags & InUse) != 0;

    /// Stops the offer, or brings it back if that is how the user has it. Windows forgets this by itself at the next sign-in, so nothing is lost if we crash.
    /// Those who use Sticky Keys also switch it off with those five taps, so then we leave it as it is.
    public static void Offer(bool allowed)
    {
        var now = Now();
        int wanted = allowed && Saved ? now.Flags | Offered : allowed || On ? now.Flags : now.Flags & ~Offered;
        if (wanted == now.Flags) return;
        now.Flags = wanted;
        SystemParametersInfo(0x3B, now.Size, ref now, 0);
    }

    static bool Saved
    {
        get
        {
            using var saved = Registry.CurrentUser.OpenSubKey(@"Control Panel\Accessibility\StickyKeys");
            return !int.TryParse(saved?.GetValue("Flags") as string, out int flags) || (flags & Offered) != 0;
        }
    }

    static State Now()
    {
        var state = new State { Size = Marshal.SizeOf<State>() };
        SystemParametersInfo(0x3A, state.Size, ref state, 0);
        return state;
    }

    [StructLayout(LayoutKind.Sequential)] struct State { public int Size, Flags; }
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int size, ref State state, int save);
}
