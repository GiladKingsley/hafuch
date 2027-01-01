using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Hafuch;

/// <summary>
/// Decides what to do about each key, and does it. Everything here runs on one thread, which has a message loop;
/// only `Hear` is called from the listening one.
/// </summary>
public sealed class App : IDisposable
{
    readonly Outside world;
    readonly Settings settings;
    readonly SynchronizationContext own = SynchronizationContext.Current;
    readonly KeyHold hold = new();
    readonly TapDetector taps;
    readonly System.Windows.Forms.Timer pause = new() { Interval = (int)(PauseLength * 1000) };
    IntPtr en, he;

    public readonly Session Session;
    public bool Busy { get; private set; }
    /// Something was fixed, either because the user asked or not.
    public event Action<bool>? Fixed;

    /// A space went by while a fix was under way, or before we knew whether this is a password box.
    bool missedSpace;
    /// The last automatic fix, and the layout it switched to. Null once the language key is the user's again.
    readonly Stopwatch sinceFix = new();
    bool JustFixed => sinceFix.IsRunning && sinceFix.Elapsed.TotalSeconds < 1;
    IntPtr? switchedTo;
    /// We turned Caps Lock off, as what it typed came out wrong.
    bool tookCaps;
    /// Counts the times the caret may have moved, so that we notice when it happens while we wait for something.
    int places;
    bool password, askedAboutPassword;
    /// Counts the times we asked. The last question counts, and while it is open nothing is fixed unasked.
    int asked;
    bool asking;
    /// Counts keys and clicks, on the listening thread. As long as it is what it was at an automatic fix, Ctrl+Z is about that fix.
    int heard, heardAtFix = -1;
    /// The key that set off the user's own shortcut, for as long as it is down. Only for the listening thread.
    Keys pressed;
    /// Waits for the user to pick a shortcut.
    volatile Action<Combination?>? picking;

    /// How long without a key counts as having stopped.
    public const double PauseLength = 0.6;

    /// How long a text box may take to make up its mind about the keyboard, in seconds.
    const double Settling = 0.15;

    /// Needs an English and a Hebrew layout.
    public App(IntPtr english, IntPtr hebrew, Model model, Settings settings, Outside world)
    {
        (en, he, this.settings, this.world) = (english, hebrew, settings, world);
        Session = new Session(Installed.Read(en, he), model);
        taps = new TapDetector(settings.Trigger);
        pause.Tick += (_, _) => { pause.Stop(); FixUnasked(paused: true); };
    }

    public void Dispose() => pause.Dispose();

    IntPtr LayoutFor(Lang lang) => lang == Lang.En ? en : he;

    // ---- Listening

    /// Called on the listening thread. True when the key is to be kept from everyone else, for now.
    public bool Hear(KeyEvent e, Held system)
    {
        lock (hold.Gate)
        {
            hold.Follow(ref e, system);
            if (IsPick(e) || IsShortcut(e)) return true;
            bool kept = hold.Keep(e);
            if (e.Down && Keyboard.HeldBy(e.Key) == Held.None)
            {
                bool afterFix = Volatile.Read(ref heard) == Volatile.Read(ref heardAtFix);
                Interlocked.Increment(ref heard);
                if (!kept && afterFix && e.Key == Keys.Z && e.Has(Held.Ctrl) && !e.Has(Held.Shift | Held.Alt | Held.Win)) { own.Post(_ => TakeBack(), null); return true; }
            }
            if (!kept) { var passed = e; own.Post(_ => Handle(passed), null); }
            return kept;
        }
    }

    /// Called on the listening thread. A click may have moved the caret.
    public void HearClick()
    {
        Interlocked.Increment(ref heard);
        var waiting = picking;
        picking = null;
        own.Post(_ => { taps.Interrupt(); Forget(); waiting?.Invoke(null); }, null);
    }

    /// The user's own keys do nothing but what we do, however long they are held. Someone else has to stop a menu from opening when Alt or Win comes up.
    bool IsShortcut(KeyEvent e)
    {
        if (e.Key == pressed && pressed != Keys.None) { if (!e.Down) pressed = Keys.None; return true; }
        if (!e.Down || settings.Own?.Matches(e) != true) return false;
        pressed = e.Key;
        own.Post(_ =>
        {
            taps.Interrupt();
            pause.Stop();
            KeepMenusShut(e);
            Fix();
        }, null);
        return true;
    }

    void KeepMenusShut(KeyEvent e) { if (e.Has(Held.Alt | Held.Win)) _ = world.Send(Keyboard.Press(Keyboard.Nothing)); }

    /// Calls `done` with the next keys that will do for a shortcut, or with null if the user changes their mind. Until then only Shift and its like reach any program.
    public void Pick(Action<Combination?>? done) => picking = done;

    bool IsPick(KeyEvent e)
    {
        if (picking is not { } done || !e.Down || Keyboard.HeldBy(e.Key) != Held.None) return false;
        var keys = e.Key == Keys.Escape ? null : new Combination(e.Key, e.Held);
        if (keys?.IsUsable == false) return true;
        picking = null;
        pressed = e.Key;
        own.Post(_ => { KeepMenusShut(e); done(keys); }, null);
        return true;
    }

    /// `text` is what the key typed, when that was up to us.
    void Handle(KeyEvent e, string? text = null)
    {
        if (Keyboard.HeldBy(e.Key) is var modifier && modifier != Held.None)
        {
            pause.Stop();
            if (taps.Trigger != settings.Trigger) taps.Trigger = settings.Trigger;
            var others = e.Held & ~((modifier & Held.Shift) != 0 ? Held.Shift : (modifier & Held.Ctrl) != 0 ? Held.Ctrl : modifier);
            if (taps.Modifier((int)e.Key, e.Down, others != Held.None, e.Time) && picking == null && !world.StickyKeys) Fix();
            return;
        }
        if (!e.Down) return;
        taps.Interrupt();
        pause.Stop();
        if (!askedAboutPassword) AskAboutPassword();
        if (!password || MovesCaret(e.Key)) Key(e, text);
    }

    /// The caret may be anywhere now, so nothing we remember can be relied on.
    public void Forget()
    {
        places++;
        pause.Stop();
        Session.Reset();
        if (!JustFixed) Session.ForgetReplaced();
        switchedTo = null;
        tookCaps = password = askedAboutPassword = asking = missedSpace = false;
        asked++;
    }

    /// The focus went to another box without the user doing it, as far as we know. What was typed may still be before the caret.
    public void FocusChanged() => askedAboutPassword = false;

    /// Windows does not announce password boxes the way macOS does. So we ask, once for each place the caret goes to,
    /// and forget whatever was typed by the time the answer comes.
    async void AskAboutPassword()
    {
        askedAboutPassword = asking = true;
        int question = ++asked;
        var answer = await world.IsPassword();
        if (question != asked) return;
        asking = false;
        if (answer == true) { Forget(); askedAboutPassword = true; }
        password = answer ?? password;
        if (missedSpace && !Busy) { missedSpace = false; if (!password) Watch(afterSpace: true); }
    }

    static bool MovesCaret(Keys key) => key is Keys.Enter or Keys.Tab or Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown;

    void Key(KeyEvent e, string? text)
    {
        bool ctrl = e.Has(Held.Ctrl), alt = e.Has(Held.Alt), win = e.Has(Held.Win), altGr = ctrl && alt && !win;
        if (MovesCaret(e.Key)) { Forget(); return; }
        switch (e.Key)
        {
            case Keys.Space when win || ctrl: return;  // Switching layout.
            case Keys.C or Keys.Insert when ctrl && !alt: return;
            case Keys.Insert when e.Has(Held.Shift): Forget(); return;  // Pasting.
            case Keys.Escape or Keys.Delete or Keys.CapsLock or Keys.NumLock: return;
            case Keys.Z when ctrl && !alt && !win:
                Undone();
                return;
            case Keys.Back when !alt && !win:
                if (ctrl) Session.DeleteWord(); else Session.Backspace();
                return;
        }
        if (win || ctrl != alt) { Forget(); return; }

        var layout = world.Layout;
        var current = Installed.LangOf(layout);
        UseLayout(layout, current);
        if (e.Key == Keys.Packet)
        {
            // Another program is typing, such as a dictation tool. It sends characters, not keys.
            foreach (var s in Session.Layouts.Strokes(((char)e.Scan).ToString())) Session.Type(s.Code, s.Shift, false, s.Shown, s.Lang);
            return;
        }
        text ??= Installed.Prints((int)e.Key, e.Code, e.Has(Held.Shift), e.CapsLock, altGr, layout);
        if (text.Length == 0)
        {
            // Ctrl+Alt is a shortcut when it types nothing. On its own, a key like F5 or the volume leaves the text as it is.
            if (altGr) Forget();
            return;
        }
        Session.Type(altGr ? 0 : e.Code, e.Has(Held.Shift), e.CapsLock, text, current ?? Lang.En);
        Watch(afterSpace: e.Key == Keys.Space);
    }

    /// There may be several English or Hebrew layouts. The one in use is the one that counts.
    void UseLayout(IntPtr layout, Lang? lang)
    {
        if (lang == null || Installed.Same(layout, LayoutFor(lang.Value))) return;
        if (lang == Lang.En) en = layout; else he = layout;
        Session.Layouts = Installed.Read(en, he);
    }

    /// Undoing our fix brings the old text back, so bring the layout back too.
    void Undone()
    {
        if (Session.DeclineFix() is { } lang) { if (tookCaps) _ = PressCaps(on: true); _ = world.Select(LayoutFor(lang)); }
        Forget();
    }

    /// Ctrl+Z right after an automatic fix. Programs each have their own idea of what one step is, and may undo a single letter
    /// of ours or all that was typed before. So this one we do ourselves, as if the shortcut had been pressed.
    void TakeBack()
    {
        taps.Interrupt();
        pause.Stop();
        if (!Busy && Session.TakingBack != null) { Fix(undo: true); return; }
        // The caret has gone elsewhere since. There it means what it always does.
        _ = world.Send(Keyboard.Shortcut(Keys.Z, Keyboard.HeldNow()));
        Undone();
    }

    /// Whether our fix is still right before the caret, as far as the program says. Ctrl+Z must never delete anything else.
    async Task<bool> StillThere()
    {
        int place = places;
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 200;)
        {
            var field = await world.Field(150);
            if (place != places || Session.TakingBack is not { } back || field is { IsText: false } or { IsPassword: true }) return false;
            if (field?.BeforeCaret is not { } text || field.ShowsNothing || Plain(text).EndsWith(back.Delete, StringComparison.OrdinalIgnoreCase)) return true;
            // Browsers may still show what was there before the fix.
            await Task.Delay(8);
        }
        return false;
    }

    async Task<Lang?> LeaveUndoing()
    {
        await world.Send(Keyboard.Shortcut(Keys.Z, hold.Seen));
        Undone();
        return null;
    }

    // ---- Fixing when asked

    async void Fix(bool undo = false)
    {
        if (Busy || password) { world.Beep(); return; }
        Busy = true;
        switchedTo = null;
        Volatile.Write(ref heardAtFix, -1);
        using var quick = new ShortWaits();
        hold.Begin();
        Lang? lang = null;
        try { lang = undo && !await StillThere() ? await LeaveUndoing() : await Apply(); }
        finally { await Finish(lang); }
        if (lang != null) Fixed?.Invoke(true);
    }

    /// Returns the language to go on in, or null when there was nothing to fix.
    async Task<Lang?> Apply()
    {
        int place = places;
        var field = await world.Field(250);
        // The user clicked somewhere else meanwhile.
        if (place != places) return null;
        Edit? edit = null;
        int extra = 0;
        bool overSelection = false;
        if (field?.IsPassword == true) Forget();
        else if (!Session.IsEmpty)
        {
            edit = Session.Press();
            // Selecting text clears the session, so a selection here is an inline suggestion (address bars).
            // The first backspace only dismisses it.
            if (field?.Selection.Length > 0) extra = 1;
        }
        // Nothing was typed, and what there is to see is not for changing.
        else if (field is { IsText: false } || Settings.IsTerminal(world.Front)) { }
        else if (field?.Selection.Length > 0)
        {
            edit = Session.Press(field.Selection);
            overSelection = true;
        }
        else if (field is { ShowsNothing: false, Line: { } line } && line.Any(c => !char.IsWhiteSpace(c)))
        {
            Session.Load(Plain(line));
            edit = Session.Press();
        }
        else if (field?.ShowsNothing != false && await world.CopySelection(() => hold.Seen) is { } text && place == places)
        {
            edit = Session.Press(text);
            overSelection = true;
        }
        if (edit is not { } e) { world.Beep(); return null; }

        string? screen = field?.BeforeCaret is { } before ? Plain(before) : null, seen = overSelection ? "" : extra == 0 && screen?.EndsWith(e.Delete, StringComparison.Ordinal) == true ? e.Delete : null;
        int count = overSelection ? 0 : Screen.DeletionCount(e.Delete, screen) + extra;
        if (e.Insert.Any(char.IsControl) || e.Insert.Length > 400)
        {
            // Typing a line break could send a chat message; pasting one does not.
            if (!await world.Paste(count, e.Insert, () => hold.Seen, seen)) { world.Beep(); Forget(); return null; }
        }
        else await world.Replace(count, e.Insert, hold.Seen, seen);
        if (await GoOn(e)) KeepLayout(LayoutFor(e.Lang), Settling);
        return e.Lang;
    }

    /// Leaves the keyboard ready for the next word.
    async Task<bool> GoOn(Edit edit)
    {
        if (edit.Caps && edit.Lang == Lang.He && world.CapsLock) await PressCaps(on: false);
        else if (edit.Caps && edit.Lang == Lang.En && tookCaps) await PressCaps(on: true);
        return await world.Select(LayoutFor(edit.Lang));
    }

    Task PressCaps(bool on)
    {
        tookCaps = !on;
        return world.CapsLock != on ? world.Send(Keyboard.Press(Keys.CapsLock)) : Task.CompletedTask;
    }

    /// Passes on what was typed meanwhile, in the language now in use.
    async Task LetGo(Lang? lang)
    {
        var typed = new HashSet<int>();
        int place = places;
        // The box may yet go back to the old layout for a moment, and a key that came just then would be in the wrong language.
        var clock = lang != null && world.PicksKeyboard ? Stopwatch.StartNew() : null;
        while (true)
        {
            bool settling = clock?.Elapsed.TotalSeconds < Settling && place == places;
            var kept = hold.Take(stay: settling);
            if (kept.Count == 0)
            {
                if (!settling) return;
                await Task.Delay(5);
                continue;
            }
            bool caps = world.CapsLock;
            var keys = new List<Input>();
            var heard = new List<(KeyEvent, string?)>();
            foreach (var key in kept)
            {
                var e = key;
                if (e.IsPartOfAltGr) continue;
                if (!e.Down && typed.Remove(e.Code)) continue;
                string? text = null;
                // The program may not have changed its layout yet, so it gets letters rather than keys.
                if (lang is { } now && e.Down && e.Key != Keys.Packet && !e.Has(Held.Ctrl | Held.Alt | Held.Win))
                {
                    e.CapsLock = caps;
                    text = Installed.Prints((int)e.Key, e.Code, e.Has(Held.Shift), caps, false, LayoutFor(now));
                    if (text.Length == 0 || text == Installed.Prints((int)e.Key, e.Code, e.Has(Held.Shift), caps, false, LayoutFor(now.Other()))) text = null;
                }
                if (text == null) keys.Add(Keyboard.Again(e));
                else { Keyboard.Type(keys, text); typed.Add(e.Code); }
                heard.Add((e, text));
            }
            await world.Send(keys);
            foreach (var (e, text) in heard) Handle(e, text);
            // Lets clicks and keys in the queue have their turn.
            await Task.Yield();
        }
    }

    /// Whatever happened before, the keyboard is the user's again after this.
    async Task Finish(Lang? lang)
    {
        try { await LetGo(lang); }
        finally { Busy = false; }
        if (!missedSpace || asking) return;
        missedSpace = false;
        Watch(afterSpace: true);
    }

    // ---- Fixing as the user types

    void Watch(bool afterSpace)
    {
        if (Busy && afterSpace) missedSpace = true;
        if (!settings.Automatic || Busy || settings.IsQuiet(world.Front)) return;
        if (afterSpace) FixUnasked(paused: false);
        pause.Stop();
        pause.Start();
    }

    async void FixUnasked(bool paused)
    {
        if (Busy || password || Session.AutomaticFix(paused) is not { } first) return;
        if (asking) { missedSpace = true; return; }
        Busy = true;
        pause.Stop();
        using var quick = new ShortWaits();
        int heardBefore = Volatile.Read(ref heard);
        hold.Begin();
        Lang? lang = null;
        try
        {
            // Keys may have got in just before the hold. They are in our queue already, ahead of this.
            await Task.Yield();
            // The user may also click elsewhere while we look.
            if (Session.AutomaticFix(paused) is { } fix && (!paused || fix.Edit == first.Edit) && await Deletions(fix) is { } found
                && Session.AutomaticFix(paused)?.Edit == fix.Edit)
            {
                Session.Accept(fix);
                // Or the fix before this one would still be keeping its own layout.
                switchedTo = null;
                await world.Replace(found.Count, fix.Edit.Insert, hold.Seen, found.Seen);
                sinceFix.Restart();
                lang = fix.Edit.Lang;
                if (await GoOn(fix.Edit)) KeepLayout(LayoutFor(fix.Edit.Lang), 0.8);
            }
        }
        finally
        {
            if (lang != null) Volatile.Write(ref heardAtFix, heardBefore);
            await Finish(lang);
        }
        if (lang != null) Fixed?.Invoke(false);
    }

    /// Someone who notices the mistake reaches for the language key. If we got there first, that key would take them
    /// back to the wrong layout, so right after a fix we stay where the fix left us.
    /// Even when asked, we stay for a moment: rich text boxes set the keyboard to match the text that our backspaces bring them to.
    async void KeepLayout(IntPtr layout, double seconds)
    {
        switchedTo = layout;
        int place = places;
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds;)
        {
            await Task.Delay(20);
            if (place != places || switchedTo != layout) return;
            if (Installed.Same(world.Layout, layout)) continue;
            await world.Select(layout);
            // That soon, it was the box. After that it is the user, whom we do this to only once.
            if (clock.Elapsed.TotalSeconds > Settling) break;
        }
        if (switchedTo == layout) switchedTo = null;
    }

    /// How many backspaces an automatic fix needs, or null when this is no place for one.
    /// Unasked, so unlike a press it does nothing if the screen shows something other than what was typed.
    async Task<(int Count, string? Seen)?> Deletions(Session.Proposal fix)
    {
        string typed = fix.Edit.Delete, screen = "";
        int extra = 0;
        // The key that set us off may not have reached the text box yet.
        for (int i = 0; i < 10; i++)
        {
            var field = await world.Field(50);
            if (field is { IsText: false } or { IsPassword: true }) return null;
            if (field?.BeforeCaret is not { } text || field.ShowsNothing) return (Screen.DeletionCount(typed, null), null);
            screen = Plain(text);
            extra = field.Selection.Length > 0 ? 1 : 0;
            if (screen.EndsWith(typed, StringComparison.Ordinal)) break;
            await Task.Delay(8);
        }
        // Typed into the middle of a word: we only know part of it.
        if (fix.Before.Length == 0 && screen.Length > typed.Length && screen.EndsWith(typed, StringComparison.Ordinal) && char.IsLetter(screen[screen.Length - typed.Length - 1])) return null;
        return Screen.FoundCount(typed, screen, fix.Before, JustFixed ? fix.Replaced : "") is { } count
            ? (count + extra, extra == 0 && screen.EndsWith(typed, StringComparison.Ordinal) ? typed : null) : null;
    }

    /// Web pages show a space at the end of a line as one that does not break.
    static string Plain(string text) => text.Replace('\u00a0', ' ');
}

/// <summary>Windows rounds short waits up to 16 ms unless asked not to.</summary>
readonly struct ShortWaits : IDisposable
{
    public ShortWaits() => timeBeginPeriod(1);
    public void Dispose() => timeEndPeriod(1);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
}
