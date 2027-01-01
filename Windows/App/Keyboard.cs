using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hafuch;

/// <summary>Modifier keys that are down. Left and right are told apart, so that each can be let go and pressed again.</summary>
[Flags]
public enum Held
{
    None = 0, LeftShift = 1, RightShift = 2, LeftCtrl = 4, RightCtrl = 8, LeftAlt = 16, RightAlt = 32, LeftWin = 64, RightWin = 128,
    Shift = LeftShift | RightShift, Ctrl = LeftCtrl | RightCtrl, Alt = LeftAlt | RightAlt, Win = LeftWin | RightWin,
}

/// <summary>A key going down or up, as Windows reports it before any program sees it.</summary>
public struct KeyEvent
{
    public Keys Key;
    public int Scan;
    public bool Down, Extended, CapsLock;
    /// In seconds, from any starting point.
    public double Time;
    /// What is down once this key has done its part.
    public Held Held;

    public readonly bool Has(Held any) => (Held & any) != 0;
    /// Where the key is. Keypad keys share numbers with others, and are told apart by being extended.
    public readonly int Code => Extended ? Scan | 0x100 : Scan;
    /// Windows sends a Ctrl of its own with every AltGr, and will do so again when we send the AltGr.
    public readonly bool IsPartOfAltGr => Key == Keys.LControlKey && Scan == AltGrCtrl;
    public const int AltGrCtrl = 0x21D;
}

/// <summary>One step of SendInput: a key or a character, down or up.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Input
{
    readonly int type;
    readonly Body body;
    // Windows expects room for the largest kind of input.
    readonly int unused1, unused2;

    /// Apart, as it has to begin where a pointer could.
    [StructLayout(LayoutKind.Sequential)]
    struct Body { public ushort Key, Scan; public uint Flags, Time; public IntPtr Extra; }

    public const uint Extended = 1, Up = 2, Character = 4;

    public Input(Keys key, int scan, uint flags)
    {
        type = 1;
        body = new Body { Key = (ushort)key, Scan = (ushort)scan, Flags = flags, Extra = (IntPtr)Keyboard.Mark };
        (unused1, unused2) = (0, 0);
    }

    public readonly Keys Key => (Keys)body.Key;
    public readonly int Scan => body.Scan;
    public readonly uint Flags => body.Flags;
    public readonly bool IsOurs => body.Extra == (IntPtr)Keyboard.Mark;
}

/// <summary>Types into whatever has focus, the same way a keyboard would, so it works in any program.</summary>
public static class Keyboard
{
    /// Stamped on everything we send, so that we do not mistake it for the user's.
    public const int Mark = 0x48414655;

    /// A key that does nothing. Between Alt or Win going down and up, it keeps the menu from opening.
    public const Keys Nothing = (Keys)0xE8;

    static readonly (Held Held, Keys Key)[] Modifiers =
    [
        (Held.LeftShift, Keys.LShiftKey), (Held.RightShift, Keys.RShiftKey), (Held.LeftCtrl, Keys.LControlKey), (Held.RightCtrl, Keys.RControlKey),
        (Held.LeftAlt, Keys.LMenu), (Held.RightAlt, Keys.RMenu), (Held.LeftWin, Keys.LWin), (Held.RightWin, Keys.RWin),
    ];

    public static Held HeldBy(Keys key)
    {
        foreach (var m in Modifiers) if (m.Key == key) return m.Held;
        return Held.None;
    }

    /// The modifiers Windows believes are down.
    public static Held HeldNow()
    {
        var held = Held.None;
        foreach (var m in Modifiers) if (GetAsyncKeyState(m.Key) < 0) held |= m.Held;
        return held;
    }

    /// Backspaces and then text. Keys the user is holding would change what ours do (Ctrl+Backspace deletes a word),
    /// so they are let go first and pressed again after.
    public static List<Input> Replacement(int delete, string insert, Held held)
    {
        var keys = new List<Input>();
        Around(keys, held, () =>
        {
            for (int i = 0; i < delete; i++) Tap(keys, Keys.Back);
            Type(keys, insert);
        });
        return keys;
    }

    /// Ctrl and another key.
    public static List<Input> Shortcut(Keys key, Held held)
    {
        var keys = new List<Input>();
        Around(keys, held, () =>
        {
            keys.Add(Press(Keys.LControlKey, true));
            Tap(keys, key);
            keys.Add(Press(Keys.LControlKey, false));
        });
        return keys;
    }

    public static List<Input> Press(Keys key) { var keys = new List<Input>(); Tap(keys, key); return keys; }

    static void Around(List<Input> keys, Held held, Action send)
    {
        bool opensMenu = (held & (Held.Alt | Held.Win)) != 0;
        if (opensMenu) Tap(keys, Nothing);
        foreach (var m in Modifiers) if ((held & m.Held) != 0) keys.Add(Press(m.Key, false));
        send();
        foreach (var m in Modifiers) if ((held & m.Held) != 0) keys.Add(Press(m.Key, true));
        if (opensMenu) Tap(keys, Nothing);
    }

    /// Characters, whatever the layout.
    public static void Type(List<Input> keys, string text)
    {
        foreach (char c in text)
        {
            keys.Add(new Input(0, c, Input.Character));
            keys.Add(new Input(0, c, Input.Character | Input.Up));
        }
    }

    /// A key of the user's that we held back, just as it was.
    public static Input Again(KeyEvent e) => e.Key == Keys.Packet
        ? new Input(0, e.Scan, Input.Character | (e.Down ? 0 : Input.Up))
        : new Input(e.Key, e.Scan, (e.Extended ? Input.Extended : 0) | (e.Down ? 0 : Input.Up));

    static void Tap(List<Input> keys, Keys key) { keys.Add(Press(key, true)); keys.Add(Press(key, false)); }

    static Input Press(Keys key, bool down)
    {
        bool extended = key is Keys.RControlKey or Keys.RMenu or Keys.LWin or Keys.RWin or Keys.Insert;
        return new Input(key, (int)MapVirtualKey((uint)key, 0), (extended ? Input.Extended : 0) | (down ? 0 : Input.Up));
    }

    /// The listener hears what we send before this is over. That matters for the Ctrl that Windows adds to our AltGr, which has no mark.
    public static volatile bool IsSending;

    /// All in one call, as nothing else can then get in between.
    public static void Send(List<Input> keys)
    {
        if (keys.Count == 0) return;
        IsSending = true;
        SendInput((uint)keys.Count, [.. keys], Marshal.SizeOf<Input>());
        IsSending = false;
    }

    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] keys, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(Keys key);
}

/// <summary>Holds back the keys pressed during a rewrite, so that they cannot land in the middle of it.</summary>
public sealed class KeyHold
{
    static readonly TimeSpan Longest = TimeSpan.FromSeconds(1);
    /// Whoever lets a key pass holds this until the key is in line to be dealt with. So once a hold has begun, every earlier key is.
    public readonly object Gate = new();
    List<KeyEvent> kept = [];
    Stopwatch? since;
    Held held, seen;

    /// Every key comes through here first, to learn what is held down with it.
    /// `system` is what Windows believes is down; it does not know of keys we held back, so those we count ourselves.
    public void Follow(ref KeyEvent e, Held system)
    {
        lock (Gate)
        {
            if (since == null) held = system;
            var own = Keyboard.HeldBy(e.Key);
            held = e.Down ? held | own : held & ~own;
            e.Held = held;
        }
    }

    /// True when the key was taken. Never for longer than a second, whatever goes wrong.
    public bool Keep(KeyEvent e)
    {
        lock (Gate)
        {
            if (since == null || since.Elapsed > Longest)
            {
                // It overtakes any that are still kept, and a modifier sent down after it came up would stay down.
                if (Keyboard.HeldBy(e.Key) is var own && own != Held.None) kept.RemoveAll(k => Keyboard.HeldBy(k.Key) == own);
                seen = held;
                return false;
            }
            kept.Add(e);
            return true;
        }
    }

    public void Begin()
    {
        lock (Gate) { (since, kept, seen) = (Stopwatch.StartNew(), [], held); }
    }

    /// The modifiers that programs see as down. During a hold that is not always what the user is holding.
    public Held Seen { get { lock (Gate) return seen; } }

    /// What was held back since the last time. When there is nothing, the hold is over, unless it is to `stay`.
    public List<KeyEvent> Take(bool stay = false)
    {
        lock (Gate)
        {
            var all = kept;
            kept = [];
            if (all.Count == 0 && !stay) since = null; else since?.Restart();
            return all;
        }
    }
}
