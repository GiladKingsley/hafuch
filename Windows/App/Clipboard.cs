using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Hafuch;

/// <summary>Borrowing the clipboard, for programs that do not say what is selected and for long texts. Always put back afterwards.</summary>
sealed class Clipboard
{
    const uint Text = 13;
    static readonly uint[] Notes = [RegisterClipboardFormat("DataObject"), RegisterClipboardFormat("Ole Private Data")];
    readonly NativeWindow owner = new();

    /// Ctrl+Insert, as Ctrl+C would stop whatever is running in a terminal.
    public async Task<string?> CopySelection(Func<Held> held)
    {
        uint before = GetClipboardSequenceNumber();
        if (await Read() is not { } saved) return null;
        Keyboard.Send(Keyboard.Shortcut(Keys.Insert, held()));
        for (int i = 0; i < 25 && GetClipboardSequenceNumber() == before; i++) await Task.Delay(10);
        if (GetClipboardSequenceNumber() == before) return null;
        string? text = null;
        if (await Read() is { } copied)
            foreach (var (format, data) in copied) if (format == Text) text = System.Text.Encoding.Unicode.GetString(data);
        await Write(saved);
        text = text?.Split('\0')[0];
        // Code editors copy the whole line when nothing is selected; that is not a selection.
        return string.IsNullOrEmpty(text) || text!.EndsWith("\n") ? null : text;
    }

    /// The old clipboard comes back a moment later, unless someone else has used it by then.
    /// Nothing is deleted before the text is ready to take its place. False when it could not be.
    public async Task<bool> Paste(int delete, string text, Func<Held> held)
    {
        if (await Read() is not { } saved || !await Write([(Text, System.Text.Encoding.Unicode.GetBytes(text + "\0"))])) return false;
        uint ours = GetClipboardSequenceNumber();
        var keys = delete > 0 ? Keyboard.Replacement(delete, "", held()) : [];
        keys.AddRange(Keyboard.Shortcut(Keys.V, held()));
        Keyboard.Send(keys);
        PutBack();
        return true;
        async void PutBack()
        {
            await Task.Delay(300);
            if (GetClipboardSequenceNumber() == ours) await Write(saved);
        }
    }

    /// Another program may have it open just now.
    async Task<bool> Open()
    {
        if (owner.Handle == IntPtr.Zero) owner.CreateHandle(new CreateParams { Parent = (IntPtr)(-3) /* never shown */ });
        for (int i = 0; i < 10; i++)
        {
            if (OpenClipboard(owner.Handle)) return true;
            await Task.Delay(10);
        }
        return false;
    }

    /// Everything that is kept as plain memory. Windows makes the rest, such as bitmaps, from those again.
    async Task<List<(uint Format, byte[] Data)>?> Read()
    {
        if (!await Open()) return null;
        try
        {
            var all = new List<(uint, byte[])>();
            for (uint format = 0; (format = EnumClipboardFormats(format)) != 0;)
            {
                // Pictures held by Windows, and the notes OLE leaves about the program that copied, mean nothing once copied out.
                if (format is 2 or 3 or 9 or 14 or (>= 0x80 and < 0xC000) || Notes.Contains(format)) continue;
                var memory = GetClipboardData(format);
                var start = memory == IntPtr.Zero ? IntPtr.Zero : GlobalLock(memory);
                if (start == IntPtr.Zero) continue;
                byte[] data = new byte[(int)GlobalSize(memory)];
                Marshal.Copy(start, data, 0, data.Length);
                GlobalUnlock(memory);
                all.Add((format, data));
            }
            return all;
        }
        finally { CloseClipboard(); }
    }

    /// Kept out of the clipboard history: what is ours is nobody's business, and what is theirs is there already.
    async Task<bool> Write(List<(uint Format, byte[] Data)> all)
    {
        if (!await Open()) return false;
        try
        {
            EmptyClipboard();
            foreach (var (format, data) in all) Set(format, data);
            Set(RegisterClipboardFormat("CanIncludeInClipboardHistory"), new byte[4]);
            Set(RegisterClipboardFormat("CanUploadToCloudClipboard"), new byte[4]);
            return true;
        }
        finally { CloseClipboard(); }
    }

    static void Set(uint format, byte[] data)
    {
        const uint movable = 2;
        var memory = GlobalAlloc(movable, (UIntPtr)Math.Max(data.Length, 1));
        var start = GlobalLock(memory);
        if (start == IntPtr.Zero) return;
        Marshal.Copy(data, 0, start, data.Length);
        GlobalUnlock(memory);
        // From here on it belongs to Windows.
        if (SetClipboardData(format, memory) == IntPtr.Zero) GlobalFree(memory);
    }

    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr memory);
}
