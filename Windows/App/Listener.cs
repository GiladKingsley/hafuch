using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Hafuch;

/// <summary>
/// Hears every key and click. Runs on its own thread and only passes them on, so typing does not wait on the work we do,
/// and Windows has no reason to drop us for being slow.
/// </summary>
public sealed class Listener : IDisposable
{
    delegate IntPtr Hook(int code, IntPtr message, IntPtr data);

    readonly Func<KeyEvent, Held, bool> key;
    readonly Action click;
    readonly Hook onKey, onMouse;
    readonly ManualResetEventSlim ready = new();
    uint thread;
    int heardAt;

    /// `key` returns true to keep the key from everyone else. Both are called on the listening thread.
    public Listener(Func<KeyEvent, Held, bool> key, Action click)
    {
        (this.key, this.click, onKey, onMouse) = (key, click, OnKey, OnMouse);
        new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Listener" }.Start();
        ready.Wait();
    }

    void Listen()
    {
        thread = GetCurrentThreadId();
        IntPtr keys = IntPtr.Zero, mouse = IntPtr.Zero;
        void Install()
        {
            if (keys != IntPtr.Zero) UnhookWindowsHookEx(keys);
            if (mouse != IntPtr.Zero) UnhookWindowsHookEx(mouse);
            keys = SetWindowsHookEx(13, onKey, GetModuleHandle(null), 0);
            mouse = SetWindowsHookEx(14, onMouse, GetModuleHandle(null), 0);
            Volatile.Write(ref heardAt, Environment.TickCount);
        }
        Install();
        ready.Set();
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) if (m.message == InstallAgain) Install();
        UnhookWindowsHookEx(keys);
        UnhookWindowsHookEx(mouse);
    }

    IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            Volatile.Write(ref heardAt, Environment.TickCount);
            int flags = Marshal.ReadInt32(data, 8);
            bool ours = (int)(long)Marshal.ReadIntPtr(data, 16) == Keyboard.Mark || Keyboard.IsSending && Marshal.ReadInt32(data, 4) == KeyEvent.AltGrCtrl;
            if (!ours)
            {
                var e = new KeyEvent
                {
                    Key = (Keys)Marshal.ReadInt32(data), Scan = Marshal.ReadInt32(data, 4), Extended = (flags & 1) != 0, Down = (flags & 0x80) == 0,
                    Time = (uint)Marshal.ReadInt32(data, 12) / 1000.0, CapsLock = (GetKeyState(Keys.CapsLock) & 1) != 0,
                };
                // Programs that press keys do not always say where they are.
                if (e.Scan == 0 && e.Key != Keys.Packet) e.Scan = (int)MapVirtualKey((uint)e.Key, 0);
                if (key(e, Keyboard.HeldNow())) return (IntPtr)1;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        const int left = 0x201, right = 0x204, middle = 0x207, other = 0x20B;
        Volatile.Write(ref heardAt, Environment.TickCount);
        if (code >= 0 && (int)message is left or right or middle or other) click();
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    /// Windows stops calling a listener it found too slow, and does not say so. If the user did something we did not hear, listen anew.
    /// This also happens while a program run as administrator is in front, and is harmless.
    public void CheckHearing()
    {
        var last = new LastInput { size = 8 };
        if (GetLastInputInfo(ref last) && unchecked(last.time - Volatile.Read(ref heardAt)) > 1000) PostThreadMessage(thread, InstallAgain, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose() => PostThreadMessage(thread, Quit, IntPtr.Zero, IntPtr.Zero);

    const int Quit = 0x12, InstallAgain = 0x8000;
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public int size, time; }
    [StructLayout(LayoutKind.Sequential)] struct Message { public IntPtr window; public int message; public IntPtr w, l; public int time, x, y; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int kind, Hook hook, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern int GetMessage(out Message message, IntPtr window, uint from, uint to);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetKeyState(Keys key);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
