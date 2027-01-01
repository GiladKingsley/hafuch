using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Hafuch;

/// <summary>
/// The layouts this PC has. Windows has three Hebrew ones and many English ones, so the keys are always read from the system.
/// </summary>
public static class Installed
{
    /// Letter keys first. The order matters where one character is on two keys.
    static readonly int[] Scans = [86, 30, 31, 32, 33, 35, 34, 44, 45, 46, 47, 48, 16, 17, 18, 19, 21, 20, 2, 3, 4, 5, 7, 6, 13, 10, 8, 12, 9, 11, 27, 24, 22, 26, 23, 25, 38, 36, 40, 37, 39, 43, 51, 53, 49, 50, 52, 57, 41];

    /// Every layout of a language, in the user's order.
    public static List<IntPtr> All(Lang lang)
    {
        var all = new IntPtr[GetKeyboardLayoutList(0, null)];
        GetKeyboardLayoutList(all.Length, all);
        return all.Where(l => LangOf(l) == lang).ToList();
    }

    /// Null for a language that is neither English nor Hebrew.
    public static Lang? LangOf(IntPtr layout) => ((long)layout & 0x3FF) switch { 0x09 => Lang.En, 0x0D => Lang.He, _ => null };

    public static bool Same(IntPtr a, IntPtr b) => unchecked((int)(long)a == (int)(long)b);

    public static Layouts Read(IntPtr en, IntPtr he) =>
        new(Scans.Select(s => new Key(s, Prints(s, false, false, en), Prints(s, true, false, en), Prints(s, false, false, he), Prints(s, true, false, he))).ToList());

    /// What a key types on a layout, without pressing it.
    public static string Prints(int scan, bool shift, bool caps, IntPtr layout) => Prints(0, scan, shift, caps, false, layout);

    /// The keypad goes by `key`, as where it is does not say whether Num Lock is on. The rest go by where they are.
    public static string Prints(int key, int scan, bool shift, bool caps, bool altGr, IntPtr layout)
    {
        const uint scanToKey = 1, leaveStateAlone = 4;
        bool keypad = key is >= 0x60 and <= 0x6F;
        if (!keypad) key = scan < 0x100 ? (int)MapVirtualKeyEx((uint)scan, scanToKey, layout) : 0;
        if (key == 0) return "";
        var state = new byte[256];
        if (shift) state[0x10] = 0x80;
        if (caps) state[0x14] = 1;
        if (altGr) state[0x11] = state[0x12] = 0x80;
        var text = new StringBuilder(8);
        int count = ToUnicodeEx((uint)key, (uint)scan, state, text, text.Capacity, leaveStateAlone, layout);
        // Negative is an accent waiting for its letter.
        string typed = count < 0 ? text.ToString(0, Math.Min(1, text.Length)) : text.ToString(0, Math.Min(count, text.Length));
        return typed.Any(char.IsControl) ? "" : typed;
    }

    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? list);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint MapVirtualKeyEx(uint code, uint kind, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint key, uint scan, byte[] state, StringBuilder text, int size, uint flags, IntPtr layout);
}
