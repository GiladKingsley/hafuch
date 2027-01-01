using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Hafuch;

/// <summary>A program, known by the name of its file.</summary>
public sealed class Target(string id, string? path)
{
    /// The file name without .exe, in small letters.
    public readonly string Id = id;
    public readonly string? Path = path;

    public static Target At(string path) => new(System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant(), path);

    /// What people call it.
    public static string NameOf(string path)
    {
        try { if (FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 } name) return name; }
        catch (FileNotFoundException) { }
        return System.IO.Path.GetFileNameWithoutExtension(path);
    }
}

/// <summary>Everything the app does to the outside world or learns from it, replaceable so that tests never touch the real one.</summary>
public abstract class Outside
{
    public abstract Task Send(List<Input> keys);
    /// Deletes backwards and types. `seen` is the very text to go, when it was seen right before the caret (or "" to replace a selection).
    public abstract Task Replace(int delete, string insert, Held held, string? seen);
    /// Switches the layout where the user is typing. True once it is in use; a program may refuse.
    public abstract Task<bool> Select(IntPtr layout);
    /// The layout in use where the user is typing. Every window has its own.
    public abstract IntPtr Layout { get; }
    /// Whether the box sets the keyboard to match the text around the caret. It does so when it gets to our backspaces, some time after we sent them.
    public abstract bool PicksKeyboard { get; }
    public abstract bool CapsLock { get; }
    /// Tapping Shift or Ctrl is for Windows now, and not for us.
    public abstract bool StickyKeys { get; }
    public abstract Target? Front { get; }
    public abstract Task<Field?> Field(int within);
    /// Whether a password box has the keyboard. Null when nobody says.
    public abstract Task<bool?> IsPassword();
    public abstract Task<string?> CopySelection(Func<Held> held);
    /// The same as `Replace`, by way of the clipboard. Returns once it is on its way, or false when nothing was changed.
    public abstract Task<bool> Paste(int delete, string text, Func<Held> held, string? seen);
    public abstract void Beep();
}

/// <summary>The real thing.</summary>
public sealed class Desktop : Outside
{
    readonly Clipboard clipboard = new();

    /// The text box of Notepad since Windows 11. It loses keys that come faster than one a frame, and mixes up characters sent as keys.
    static bool LosesKeys(IntPtr box) => ClassOf(box) == "RichEditD2DPT";

    public override async Task Send(List<Input> keys)
    {
        if (!LosesKeys(Focus)) { Keyboard.Send(keys); return; }
        foreach (var key in keys)
        {
            Keyboard.Send([key]);
            if ((key.Flags & Input.Up) != 0 && Keyboard.HeldBy(key.Key) == Held.None) await Task.Delay(20);
        }
    }

    public override async Task Replace(int delete, string insert, Held held, string? seen)
    {
        var box = Focus;
        if (LosesKeys(box))
        {
            // Its own messages do it in one step, whatever the user is holding down. They overtake keys still on their way, so those first.
            if (seen == null) await Task.Delay(50);
            if (Ask(box, getSelection, out int start, out int end))
            {
                // The first backspace only deals with a selection. From here on there is no falling back: that could delete twice.
                int length = seen?.Length ?? (end > start ? delete - 1 : delete);
                Tell(box, setSelection, (IntPtr)Math.Max(start - length, 0), (IntPtr)end);
                Tell(box, replaceSelection, (IntPtr)1, insert);
                return;
            }
        }
        await Send(Keyboard.Replacement(delete, insert, held));
    }

    /// Windows' rich text boxes, under any of their names.
    public override bool PicksKeyboard => Focus is var box && !LosesKeys(box) && ClassOf(box).IndexOf("RichEdit", StringComparison.OrdinalIgnoreCase) >= 0;

    const int getSelection = 0xB0, setSelection = 0xB1, replaceSelection = 0xC2, giveUpIfStuck = 2, longest = 300;
    static bool Ask(IntPtr box, int message, out int a, out int b) => SendMessageTimeout(box, message, out a, out b, giveUpIfStuck, longest, out _) != IntPtr.Zero;
    static void Tell(IntPtr box, int message, IntPtr a, IntPtr b) => SendMessageTimeout(box, message, a, b, giveUpIfStuck, longest, out _);
    static void Tell(IntPtr box, int message, IntPtr a, string text) => SendMessageTimeout(box, message, a, text, giveUpIfStuck, longest, out _);

    public override bool CapsLock => (GetKeyState(Keys.CapsLock) & 1) != 0;
    public override bool StickyKeys => Hafuch.StickyKeys.On;
    public override Task<Field?> Field(int within) => Hafuch.Field.Focused(within);

    /// Old programs need not be asked: it shows on the box itself.
    public override Task<bool?> IsPassword()
    {
        const int style = -16, password = 0x20;
        var window = Focus;
        return ClassOf(window).IndexOf("Edit", StringComparison.OrdinalIgnoreCase) >= 0 && (GetWindowLong(window, style) & password) != 0
            ? Task.FromResult<bool?>(true) : Hafuch.Field.FocusIsPassword(2000);
    }

    public override Task<string?> CopySelection(Func<Held> held) => clipboard.CopySelection(held);

    public override async Task<bool> Paste(int delete, string text, Func<Held> held, string? seen)
    {
        if (!LosesKeys(Focus)) return await clipboard.Paste(delete, text, held);
        await Replace(delete, text, held(), seen);
        return true;
    }
    public override void Beep() => System.Media.SystemSounds.Beep.Play();

    /// The window the keyboard goes to, which may belong to another program than the one around it.
    static IntPtr Focus
    {
        get
        {
            var info = new ThreadInfo { size = Marshal.SizeOf<ThreadInfo>() };
            return GetGUIThreadInfo(0, ref info) && info.focus != IntPtr.Zero ? info.focus : GetForegroundWindow();
        }
    }

    public override IntPtr Layout
    {
        get
        {
            var window = Focus;
            // A console window claims to belong to the program inside it, which has no layout. Its input window tells the truth.
            if (ClassOf(window) == ConsoleClass && ImmGetDefaultIMEWnd(window) is var input && input != IntPtr.Zero) window = input;
            return GetKeyboardLayout(GetWindowThreadProcessId(window, out _));
        }
    }

    public override async Task<bool> Select(IntPtr layout)
    {
        const int request = 0x50;
        var clock = Stopwatch.StartNew();
        // A box busy with our backspaces may change its mind right away, so we ask more than once.
        for (int asked = 0; clock.ElapsedMilliseconds < 200; await Task.Delay(5))
        {
            if (clock.ElapsedMilliseconds >= asked * 50) { asked++; PostMessage(Focus, request, IntPtr.Zero, layout); }
            if (Installed.Same(Layout, layout)) return true;
        }
        return false;
    }

    const string ConsoleClass = "ConsoleWindowClass";
    (IntPtr Window, Target? Target) lastFront;

    public override Target? Front
    {
        get
        {
            var window = GetForegroundWindow();
            if (window != lastFront.Window) lastFront = (window, TargetOf(window));
            return lastFront.Target;
        }
    }

    public static Target? TargetOf(IntPtr window)
    {
        string kind = ClassOf(window);
        if (kind == ConsoleClass) return new Target("conhost", null);
        GetWindowThreadProcessId(window, out uint process);
        // Store apps live inside a window of Windows' own.
        if (kind == "ApplicationFrameWindow")
            EnumChildWindows(window, (child, _) =>
            {
                GetWindowThreadProcessId(child, out uint inner);
                if (inner == process) return true;
                process = inner;
                return false;
            }, IntPtr.Zero);
        const uint askLittle = 0x1000;
        var handle = OpenProcess(askLittle, false, process);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? Target.At(path.ToString()) : null;
        }
        finally { CloseHandle(handle); }
    }

    public static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(256);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    delegate bool EachWindow(IntPtr window, IntPtr data);
    [StructLayout(LayoutKind.Sequential)]
    struct ThreadInfo { public int size, flags; public IntPtr active, focus, capture, menu, moving, caret; public int left, top, right, bottom; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref ThreadInfo info);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, int message, out int a, out int b, int flags, int within, out IntPtr result);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr a, IntPtr b, int flags, int within, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr a, string text, int flags, int within, out IntPtr result);
    [DllImport("user32.dll")] static extern short GetKeyState(Keys key);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, EachWindow each, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr window);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
}
