using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hafuch;

/// <summary>
/// Stands in for Windows and the program being typed in: one ordered stream of keys, which reach the text box a little late.
/// The box turns keys into letters with the layout it has by then, as real ones do. Nothing here touches the PC it runs on.
/// </summary>
sealed class Desk : Outside
{
    public readonly App App;
    public readonly Settings Settings = new(null);
    readonly IntPtr en, he;
    readonly object gate = new();
    readonly Queue<Input> stream = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<(double At, string Text)> shown = [];
    readonly HashSet<Keys> down = [];
    readonly Random random;
    Lang layout;
    string box = "", clipboard = "";
    bool caps, delivering;
    volatile bool closed;

    /// What the user holds down, and has Caps Lock on.
    Held held;

    public double Lag, TellsLate, AnswersLate, SwitchLag = 0.002;
    /// Another program has the clipboard open. Asking what is in the box goes wrong in a way nobody thought of.
    public bool ClipboardTaken, Breaks;
    /// Sets the keyboard to match the text it is deleting into, as Windows' rich text boxes do.
    public bool MatchesKeyboard;
    /// Changes text by message rather than by keys, like Notepad.
    public bool InPlace;
    /// Has something selected but does not say so.
    public bool HidesSelection;
    public bool Sticky;
    public bool Readable = true, Password, KnowsPassword = true, IsText = true, Refuses;
    public string Selection = "", Program = "test";
    public Action<string>? OnDelivery;
    /// Every key that reached the program, going down.
    public Action<Keys>? OnKey;
    /// Times the program was told to undo.
    public int OnUndo;
    public int Beeps, Switches;

    public Desk(IntPtr en, IntPtr he, Model model, int seed)
    {
        (this.en, this.he, random) = (en, he, new Random(seed));
        App = new App(en, he, model, Settings, this);
        new Thread(Deliver) { IsBackground = true }.Start();
    }

    public void Close() { closed = true; App.Dispose(); }

    public string Box { get { lock (gate) return box; } set { lock (gate) { box = value; shown.Add((Now, box)); } } }
    public Lang On { get { lock (gate) return layout; } set { lock (gate) layout = value; } }
    public bool Caps { get { lock (gate) return caps; } set { lock (gate) caps = value; } }
    public string Clipboard { get { lock (gate) return clipboard; } set { lock (gate) clipboard = value; } }
    double Now => clock.Elapsed.TotalSeconds;
    IntPtr LayoutOf(Lang lang) => lang == Lang.En ? en : he;

    // ---- What the app asks of Windows

    public override Task Send(List<Input> keys)
    {
        lock (gate)
            foreach (var k in keys)
            {
                if (!k.IsOurs) throw new InvalidOperationException("sent without our mark");
                // Windows itself takes note at once, before any program hears of it.
                if (k.Key == Keys.CapsLock && (k.Flags & Input.Up) == 0) caps = !caps;
                Note(k.Key, (k.Flags & Input.Up) == 0);
                stream.Enqueue(k);
            }
        return Task.CompletedTask;
    }

    public override Task Replace(int delete, string insert, Held held, string? seen)
    {
        if (!InPlace || seen == null) return Send(Keyboard.Replacement(delete, insert, held));
        // Ahead of any keys still on their way.
        lock (gate) { if (!box.EndsWith(seen, StringComparison.Ordinal)) throw new InvalidOperationException($"\"{seen}\" is not what \"{box}\" ends with"); Box = box.Substring(0, box.Length - seen.Length) + insert; Selection = ""; }
        return Task.CompletedTask;
    }

    public override async Task<bool> Select(IntPtr wanted)
    {
        Switches++;
        await Task.Delay(TimeSpan.FromSeconds(Refuses ? 0.05 : SwitchLag));
        if (Refuses) return false;
        On = Installed.LangOf(wanted)!.Value;
        // The app looks every so often, so it learns of this a little later than everyone else.
        await Task.Delay(8);
        return true;
    }

    public override IntPtr Layout => LayoutOf(On);
    public override bool PicksKeyboard => MatchesKeyboard;
    public override bool CapsLock => Caps;
    public override bool StickyKeys => Sticky;
    public override Target? Front => new(Program, null);

    public override async Task<Field?> Field(int within)
    {
        await Task.Delay(1);
        if (Breaks) throw new NotSupportedException();
        if (!Readable) return null;
        lock (gate)
        {
            string told = TellsLate == 0 ? box : shown.LastOrDefault(s => s.At < Now - TellsLate).Text ?? "";
            return new Field { BeforeCaret = Password ? null : told, Selection = HidesSelection ? "" : Selection, IsPassword = Password, IsText = IsText };
        }
    }

    public override async Task<bool?> IsPassword() { bool hangs = AnswersLate > 0; await Task.Delay(hangs ? (int)(AnswersLate * 1000) : 5); return KnowsPassword ? Password : null; }

    public override async Task<string?> CopySelection(Func<Held> held) { await Task.Delay(5); return Selection.Length > 0 ? Selection : null; }

    public override async Task<bool> Paste(int delete, string text, Func<Held> held, string? seen)
    {
        if (ClipboardTaken) return false;
        Clipboard = text;
        if (delete > 0) await Replace(delete, "", held(), seen);
        await Send(Keyboard.Shortcut(Keys.V, held()));
        return true;
    }

    public override void Beep() => Beeps++;

    // ---- The program being typed in

    void Deliver()
    {
        while (!closed)
        {
            Input[] batch;
            lock (gate) { batch = [.. stream]; stream.Clear(); delivering = batch.Length > 0; }
            if (batch.Length > 0 && Lag > 0) Thread.Sleep(TimeSpan.FromSeconds(Lag));
            string? changed = null;
            lock (gate)
            {
                foreach (var k in batch) if (Press(k)) { shown.Add((Now, box)); changed = box; }
                delivering = false;
            }
            if (changed != null) OnDelivery?.Invoke(changed);
            Thread.Sleep(1);
        }
    }

    /// True when the text changed.
    bool Press(Input k)
    {
        var key = k.Key;
        if ((k.Flags & Input.Up) != 0) { down.Remove(key); return false; }
        if ((k.Flags & Input.Character) != 0) { Write(((char)k.Scan).ToString()); return true; }
        down.Add(key);
        OnKey?.Invoke(key);
        bool ctrl = down.Contains(Keys.LControlKey) || down.Contains(Keys.RControlKey), shift = down.Contains(Keys.LShiftKey) || down.Contains(Keys.RShiftKey);
        if (down.Contains(Keys.LMenu) || down.Contains(Keys.LWin)) return false;
        switch (key)
        {
            case Keys.Back when Selection.Length > 0: Selection = ""; return false;
            case Keys.Back:
                var all = Characters.Of(box);
                int keep = all.Count - 1;
                if (ctrl)
                {
                    while (keep >= 0 && Characters.IsSpace(all[keep])) keep--;
                    while (keep >= 0 && !Characters.IsSpace(all[keep])) keep--;
                    keep++;
                }
                if (all.Count > 0) box = string.Concat(all.Take(keep));
                if (MatchesKeyboard && box.LastOrDefault(char.IsLetter) is var near && near != 0) layout = near is >= 'א' and <= 'ת' ? Lang.He : Lang.En;
                return true;
            case Keys.Enter: Write("\n"); return true;
            case Keys.Z when ctrl: OnUndo++; return false;
            case Keys.V when ctrl: Write(clipboard); return true;
        }
        if (ctrl) return false;
        string typed = Installed.Prints((int)k.Key, k.Scan, shift, caps, false, LayoutOf(layout));
        Write(typed);
        return typed.Length > 0;
    }

    void Write(string text) { if (text.Length > 0) Selection = ""; box += text; }

    // ---- The person typing, on a thread of their own like the real keyboard

    /// Goes where a real key would: held back, or to the app and the program.
    void Real(Keys key, int scan, bool isDown)
    {
        var e = new KeyEvent { Key = key, Scan = scan, Down = isDown, Time = Now, CapsLock = Caps };
        // In the order Windows does it: we hear of a key first, then the program does.
        Held before;
        lock (gate) before = held;
        if (App.Hear(e, before)) return;
        lock (gate)
        {
            Note(key, isDown);
            if (key == Keys.CapsLock && isDown) caps = !caps;
            stream.Enqueue(new Input(key, scan, isDown ? 0 : Input.Up));
        }
    }

    void Note(Keys key, bool isDown) { var own = Keyboard.HeldBy(key); held = isDown ? held | own : held & ~own; }

    public void KeyDown(Keys key, int scan) => Real(key, scan, true);
    public void KeyUp(Keys key, int scan) => Real(key, scan, false);
    public void Tap(Keys key, int scan) { Real(key, scan, true); Real(key, scan, false); }
    public void Backspace() => Tap(Keys.Back, 14);
    public void Enter() => Tap(Keys.Enter, 28);

    public void Ctrl(Keys key, int scan) { KeyDown(Keys.LControlKey, 29); Tap(key, scan); KeyUp(Keys.LControlKey, 29); }

    /// The keys for some text, as pressed by someone who is not looking, with Shift held for capitals. Does not wait for anything we do.
    public Task Type(string meant, double least, double most, bool caps = false) => Task.Run(() =>
    {
        foreach (var k in App.Session.Layouts.Strokes(meant))
        {
            var key = k.IsSpace ? Keys.Space : (Keys)(0xB0 + k.Code);  // Any key that is not special: where it is says the rest.
            if (k.Shift) KeyDown(Keys.LShiftKey, 42);
            KeyDown(key, k.Code);
            Wait(least, most);
            KeyUp(key, k.Code);
            if (k.Shift) KeyUp(Keys.LShiftKey, 42);
            Wait(least, most);
        }
    });

    void Wait(double least, double most) => Thread.Sleep(TimeSpan.FromSeconds((least + (most - least) * random.NextDouble()) / 2));

    public Task Type(string meant) => Type(meant, 0.015, 0.025);

    /// Double-taps Shift, and waits for what comes of it.
    public async Task DoubleTap()
    {
        await Settle();
        for (int i = 0; i < 2; i++) { KeyDown(Keys.LShiftKey, 42); await Task.Delay(20); KeyUp(Keys.LShiftKey, 42); await Task.Delay(20); }
        await Settle();
    }

    /// Until everything typed so far has arrived and been dealt with.
    public async Task Settle(double seconds = 0.03)
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        for (int quiet = 0; quiet < 3;)
        {
            await Task.Delay(4);
            lock (gate) quiet = stream.Count == 0 && !delivering && !App.Busy ? quiet + 1 : 0;
        }
    }

    /// Long enough to count as having stopped typing.
    public Task Pause() => Settle(App.PauseLength + 0.1);

    public void Clear(Lang on)
    {
        lock (gate) { stream.Clear(); down.Clear(); shown.Clear(); box = ""; layout = on; caps = false; }
        (held, Lag, TellsLate, SwitchLag, Readable, Password, KnowsPassword, IsText, Refuses, Selection, Program, OnDelivery, Beeps, Switches) = (Held.None, 0, 0, 0.002, true, false, true, true, false, "", "test", null, 0, 0);
        InPlace = HidesSelection = ClipboardTaken = Breaks = MatchesKeyboard = Sticky = false;
        AnswersLate = 0;
        App.Forget();
    }

    /// Whether any modifier was left down by us, which the user would notice at the next key.
    public string StillDown { get { lock (gate) return string.Join(" ", down.Where(k => Keyboard.HeldBy(k) != Held.None)); } }
}
