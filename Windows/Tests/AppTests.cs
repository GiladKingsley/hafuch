using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hafuch;

/// <summary>The checks in Tests/app.swift, and those only Windows needs. They drive the real app, against a simulated program.</summary>
static partial class Tests
{
    /// Each group has a desk and a thread of its own, and they all run side by side.
    static void AppBehaviour(IntPtr en, IntPtr he, Model model)
    {
        // Windows takes nothing at all when this is off by a byte.
        Check("size of an input", Marshal.SizeOf<Input>(), IntPtr.Size == 8 ? 40 : 28);

        Holds();

        Func<Desk, Task>[] groups = [Asked, Keys_, Own, Selections, Automatic, TakenBack, HeldKeys, Places, CapsLock, TwoLanguages(0, 0.002), TwoLanguages(0.15, 0.03), TwoLanguages(0.4, 0.002), Nonstop(1), Nonstop(2), Nonstop(3), Nonstop(4)];
        var threads = groups.Select((group, i) =>
        {
            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                async void Run()
                {
                    var desk = new Desk(en, he, model, i + 1);
                    Application.ThreadException += (_, e) => { if (!desk.Breaks) Check($"group {i} runs", e.Exception.ToString(), "without trouble"); };
                    try { await group(desk); }
                    catch (Exception e) { Check($"group {i} runs", e.ToString(), "without trouble"); }
                    desk.Close();
                    Application.ExitThread();
                }
                SynchronizationContext.Current!.Post(_ => Run(), null);
                Application.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return thread;
        }).ToList();
        for (int i = 0; i < threads.Count; i++) if (!threads[i].Join(TimeSpan.FromSeconds(90))) Check($"group {i} ends", "still running", "in time");
    }

    /// What the hold does when a fix takes longer than it may.
    static void Holds()
    {
        var hold = new KeyHold();
        KeyEvent Event(Keys key, bool down) => new() { Key = key, Down = down };
        bool Keep(Keys key, bool down, Held system) { var e = Event(key, down); hold.Follow(ref e, system); return hold.Keep(e); }
        Keep(Keys.LControlKey, true, Held.None); hold.Begin(); Check("held when it began", hold.Seen.ToString(), "LeftCtrl");
        Check("kept", Keep(Keys.LShiftKey, true, Held.LeftCtrl).ToString(), "True"); Check("programs do not know of it", hold.Seen.ToString(), "LeftCtrl");
        Thread.Sleep(1050);
        Check("too long", Keep(Keys.LShiftKey, false, Held.LeftCtrl).ToString(), "False"); Keep(Keys.LControlKey, false, Held.LeftCtrl);
        Check("nothing to press again", hold.Seen.ToString(), "None"); Check("nothing to send down after it came up", hold.Take().Count.ToString(), "0");
        hold.Begin(); Keep(Keys.A, true, Held.None); Thread.Sleep(600); Check("taken", hold.Take().Count.ToString(), "1"); Thread.Sleep(600);
        Check("still held while there is more to pass on", Keep(Keys.B, true, Held.None).ToString(), "True");
    }

    // ---- The shortcut

    static async Task Asked(Desk d)
    {
        d.Clear(Lang.En); await d.Type("שלום מה קורה"); await d.Settle(); Check("typed wrong", d.Box, "akuo nv eurv");
        await d.DoubleTap(); Check("fixed", d.Box, "שלום מה קורה"); Check("layout switched", d.On.ToString(), "He");
        await d.DoubleTap(); Check("pressed again, reverted", d.Box, "akuo nv eurv"); Check("layout switched back", d.On.ToString(), "En");

        d.Clear(Lang.He); await d.Type("Hello World, this is a longer sentence, with 2 capitals!"); await d.DoubleTap();
        Check("long text with capitals", d.Box, "Hello World, this is a longer sentence, with 2 capitals!");

        d.Clear(Lang.En); await d.Type("see you at הבית של אמא"); await d.DoubleTap(); Check("only the wrong part", d.Box, "see you at הבית של אמא");
        await d.Type(" ועוד קצת"); await d.Settle(); Check("and typing goes on", d.Box, "see you at הבית של אמא ועוד קצת");

        d.Clear(Lang.En); d.Readable = false; await d.Type("שלום לכולם"); await d.DoubleTap(); Check("in a program that shows nothing", d.Box, "שלום לכולם");

        d.Clear(Lang.En); d.Refuses = true; await d.Type("שלום"); await d.DoubleTap(); Check("in a program that keeps its layout", d.Box, "שלום");

        d.Clear(Lang.En); d.Box = "akuo nv eurv"; await d.DoubleTap(); Check("text we never saw typed", d.Box, "שלום מה קורה");
        d.Clear(Lang.En); d.Box = "first line\r\nakuo nv"; await d.DoubleTap(); Check("only the line the caret is on", d.Box, "first line\r\nשלום מה");

        d.Clear(Lang.En); await d.DoubleTap(); Check("nothing to fix", $"{d.Box}{d.Beeps} {d.On}", "1 En");

        // An address bar completes what is typed, and shows the rest as selected.
        d.Clear(Lang.En); await d.Type("שלום"); await d.Settle(); d.Selection = "-something"; await d.DoubleTap(); Check("inline suggestion", d.Box, "שלום");

        d.Clear(Lang.En); await d.Type("שלום "); for (int i = 0; i < 3; i++) await d.DoubleTap(); Check("three times over", d.Box, "שלום ");

        d.Clear(Lang.En); d.InPlace = true; await d.Type("שלום לכולם"); await d.DoubleTap(); Check("in Notepad", d.Box, "שלום לכולם"); await d.DoubleTap(); Check("in Notepad, taken back", d.Box, "akuo kfuko");
        d.Clear(Lang.En); d.InPlace = true; d.Box = "hi "; d.Selection = "akuo nv"; await d.DoubleTap(); Check("selection in Notepad", d.Box, "hi שלום מה");

        // The switch arrives while the box is still deleting, and the box then has ideas of its own.
        d.Clear(Lang.He); d.MatchesKeyboard = true; d.Lag = 0.03; await d.Type("אני אומר hello there"); await d.DoubleTap(); await Task.Delay(200); Check("in a box that picks the keyboard by itself", $"{d.Box} {d.On}", "אני אומר hello there En");

        // Twice at once: someone who saw nothing happen yet, not someone who wants it back.
        d.Clear(Lang.En); d.SwitchLag = 0.15; await d.Type("שלום"); await d.Settle();
        for (int i = 0; i < 4; i++) { d.KeyDown(Keys.LShiftKey, 42); await Task.Delay(15); d.KeyUp(Keys.LShiftKey, 42); await Task.Delay(15); }
        await d.Settle(0.5); Check("pressed again before the first was done", d.Box, "שלום");
        Check("nothing left down", d.StillDown, "");
    }

    static async Task Keys_(Desk d)
    {
        async Task Keeps(string what, Action press)
        {
            d.Clear(Lang.En); await d.Type("שלום"); await d.Settle(); press(); await d.Settle(); d.On = Lang.En;
            await d.DoubleTap(); Check(what + " does not lose the text", d.Box, "שלום");
        }
        async Task Forgets(string what, Action press)
        {
            d.Clear(Lang.En); await d.Type("שלום"); await d.Settle(); press(); await d.Settle(); Check(what + " forgets", d.App.Session.IsEmpty.ToString(), "True");
        }
        await Keeps("Ctrl+Shift, which changes direction,", () => { d.KeyDown(Keys.RControlKey, 29); d.KeyDown(Keys.RShiftKey, 54); d.KeyUp(Keys.RShiftKey, 54); d.KeyUp(Keys.RControlKey, 29); });
        await Keeps("Alt+Shift", () => { d.KeyDown(Keys.LMenu, 56); d.KeyDown(Keys.LShiftKey, 42); d.KeyUp(Keys.LShiftKey, 42); d.KeyUp(Keys.LMenu, 56); });
        await Keeps("Win+Space", () => { d.KeyDown(Keys.LWin, 91); d.Tap(Keys.Space, 57); d.KeyUp(Keys.LWin, 91); });
        await Keeps("Ctrl+C", () => d.Ctrl(Keys.C, 46));
        await Keeps("Esc", () => d.Tap(Keys.Escape, 1));
        await Keeps("F5", () => d.Tap(Keys.F5, 63));
        await Keeps("the volume key", () => d.Tap(Keys.VolumeUp, 0));
        await Keeps("AltGr on its own", () => { d.KeyDown(Keys.LControlKey, 0x21D); d.KeyDown(Keys.RMenu, 56); d.KeyUp(Keys.LControlKey, 0x21D); d.KeyUp(Keys.RMenu, 56); });

        await Forgets("Enter", d.Enter);
        await Forgets("Tab", () => d.Tap(Keys.Tab, 15));
        await Forgets("an arrow", () => d.Tap(Keys.Left, 75));
        await Forgets("a click", d.App.HearClick);
        await Forgets("another program", d.App.Forget);
        await Forgets("Ctrl+A", () => d.Ctrl(Keys.A, 30));
        await Forgets("Ctrl+V", () => d.Ctrl(Keys.V, 47));
        await Forgets("Alt and a letter", () => { d.KeyDown(Keys.LMenu, 56); d.Tap(Keys.F, 33); d.KeyUp(Keys.LMenu, 56); });
        await Forgets("Win and a letter", () => { d.KeyDown(Keys.LWin, 91); d.Tap(Keys.V, 47); d.KeyUp(Keys.LWin, 91); });

        d.Clear(Lang.En); await d.Type("שלוםםם"); d.Backspace(); d.Backspace(); await d.DoubleTap(); Check("Backspace is tracked", d.Box, "שלום");
        d.Clear(Lang.En); await d.Type("שלום עולם"); d.Ctrl(Keys.Back, 14); await d.Settle(); Check("Ctrl+Backspace", d.Box, "akuo "); await d.DoubleTap(); Check("Ctrl+Backspace is tracked", d.Box, "שלום ");

        // ₪ and the like, typed with AltGr, belong to the text.
        d.Clear(Lang.He); await d.Type("זה עולה 5"); d.KeyDown(Keys.LControlKey, 0x21D); d.KeyDown(Keys.RMenu, 56); d.Tap(Keys.D4, 5); d.KeyUp(Keys.LControlKey, 0x21D); d.KeyUp(Keys.RMenu, 56); await d.Settle();
        string sheqel = Installed.Prints((int)Keys.D4, 5, false, false, true, d.Layout);
        Check("AltGr types and does not forget", d.App.Session.Text, "זה עולה 5" + sheqel);

        // The keypad types the same on any layout.
        d.Clear(Lang.En); await d.Type("שלום "); d.Tap(Keys.NumPad7, 71); await d.Settle(); Check("the keypad", d.App.Session.Text, "akuo 7");

        // Text that another program types, such as dictation.
        d.Clear(Lang.En); foreach (char c in "akuo") d.Tap(Keys.Packet, c); await d.Settle(); Check("typed by another program", d.App.Session.Text, "akuo");

        // Held keys repeat, and only the first press counts as a tap.
        d.Clear(Lang.En); await d.Type("שלום"); await d.Settle();
        for (int i = 0; i < 2; i++) { for (int j = 0; j < 12; j++) { d.KeyDown(Keys.LShiftKey, 42); await Task.Delay(30); } d.KeyUp(Keys.LShiftKey, 42); }
        await d.Settle(); Check("Shift held is not Shift tapped", d.Box, "akuo");

        d.Settings.Trigger = Trigger.RightCtrl;
        d.KeyDown(Keys.RControlKey, 29); await Task.Delay(40); d.KeyUp(Keys.RControlKey, 29); await d.Settle(); Check("right Ctrl as the shortcut", d.Box, "שלום");
        await d.DoubleTap(); Check("and then not Shift", d.Box, "שלום");
        d.Settings.Trigger = Trigger.DoubleCtrl; d.Clear(Lang.En); await d.Type("שלום"); await d.Settle();
        for (int i = 0; i < 2; i++) { d.KeyDown(Keys.LControlKey, 29); await Task.Delay(20); d.KeyUp(Keys.LControlKey, 29); await Task.Delay(20); }
        await d.Settle(); Check("double Ctrl as the shortcut", d.Box, "שלום");
        d.Settings.Trigger = Trigger.DoubleShift;

        // Then tapping Shift holds it down, which is what whoever does it is after.
        d.Clear(Lang.En); d.Sticky = true; await d.Type("שלום"); await d.DoubleTap(); Check("with Sticky Keys, Shift is left alone", $"{d.Box} {d.Beeps}", "akuo 0");
    }

    /// Keys the user picked.
    static async Task Own(Desk d)
    {
        async Task Press(params (Keys Key, int Scan)[] keys)
        {
            await d.Settle();
            foreach (var (key, scan) in keys) { d.KeyDown(key, scan); await Task.Delay(10); }
            foreach (var (key, scan) in keys.Reverse()) { d.KeyUp(key, scan); await Task.Delay(10); }
            await d.Settle();
        }
        (Keys, int) ctrl = (Keys.LControlKey, 29), alt = (Keys.LMenu, 56), h = (Keys.H, 35), f8 = (Keys.F8, 66), win = (Keys.LWin, 91);
        var reached = new List<Keys>();
        d.OnKey = reached.Add;

        d.Settings.Own = Combination.Parse("Ctrl+Alt+H");
        d.Clear(Lang.En); await d.Type("שלום מה קורה"); await d.Settle(); reached.Clear(); await Press(ctrl, alt, h);
        Check("own keys", $"{d.Box} {d.On} {d.StillDown}", "שלום מה קורה He "); Check("no program hears of the key", reached.Contains(Keys.H).ToString(), "False"); Check("and no menu opens", reached.Contains(Keyboard.Nothing).ToString(), "True");
        await Press(ctrl, alt, h); Check("own keys again, reverted", d.Box, "akuo nv eurv");
        await d.DoubleTap(); Check("and Shift is free", d.Box, "akuo nv eurv");
        reached.Clear(); await Press(ctrl, h); await Press(ctrl, alt, (Keys.LShiftKey, 42), h); Check("other keys with the same letter are not it", $"{reached.Count(k => k == Keys.H)} {d.Box}", "2 akuo nv eurv");
        d.Clear(Lang.He); await d.Type("זה"); reached.Clear(); await Press((Keys.LControlKey, 0x21D), (Keys.RMenu, 56), h); Check("AltGr is for typing", $"{reached.Contains(Keys.H)} {d.Beeps}", "True 0");
        d.Clear(Lang.En); await d.Type("שלום"); await d.Settle(); d.KeyDown(ctrl.Item1, 29); d.KeyDown(alt.Item1, 56); for (int i = 0; i < 20; i++) { d.KeyDown(Keys.H, 35); await Task.Delay(10); }
        d.KeyUp(Keys.H, 35); d.KeyUp(alt.Item1, 56); d.KeyUp(ctrl.Item1, 29); await d.Settle(); Check("held down it counts once", $"{d.Box} {d.Beeps} {d.StillDown}", "שלום 0 ");

        d.Settings.Own = Combination.Parse("F8");
        d.Clear(Lang.En); d.Sticky = true; await d.Type("שלום"); await Press(f8); Check("a key on its own, with Sticky Keys too", d.Box, "שלום");
        d.Clear(Lang.En); d.Lag = 0.03; var typing = d.Type("שלום "); await typing; d.Tap(Keys.F8, 66); await d.Type("מה קורה"); await d.Settle(0.1); Check("pressed in the middle of fast typing", d.Box, "שלום מה קורה");
        d.Clear(Lang.En); await Press(f8); Check("with nothing to fix it beeps", d.Beeps, 1);

        // Picking them.
        string picked = "";
        void Pick() { picked = ""; d.App.Pick(keys => picked += keys?.ToString() ?? "none"); }
        d.Clear(Lang.En); await d.Type("שלום"); await d.Settle(); reached.Clear();
        Pick(); await Press(h); await Press((Keys.Space, 57)); await Press(ctrl, (Keys.C, 46)); Check("keys that would not do", picked + d.Box, "akuo"); Check("nobody else gets them", reached.Any(k => Keyboard.HeldBy(k) == Held.None && k != Keyboard.Nothing).ToString(), "False");
        await Press(ctrl, alt, h); Check("keys that do", picked, "Ctrl+Alt+H");
        Pick(); await Press(f8); Check("the present shortcut can be picked again, and does nothing", $"{picked} {d.Box} {d.Beeps}", "F8 akuo 0");
        Pick(); await Press(win, (Keys.J, 36)); Check("Win and a letter, and the Start menu stays shut", $"{picked} {reached.Contains(Keyboard.Nothing)}", "Win+J True");
        Pick(); await Press((Keys.Escape, 1)); Check("Esc picks nothing", picked, "none");
        Pick(); d.App.HearClick(); await d.Settle(); await Press(h); Check("nor does a click, and then keys are keys", $"{picked} {reached.Contains(Keys.H)}", "none True");
        d.Settings.Trigger = Trigger.DoubleShift; Pick(); await d.Type("שלום"); await d.DoubleTap(); Check("Shift does nothing meanwhile", $"{picked}{d.Beeps}", "0"); d.App.Pick(null);
        d.OnKey = null;
    }

    static async Task Selections(Desk d)
    {
        d.Clear(Lang.En); d.Box = "hi "; d.Selection = "akuo nv"; await d.DoubleTap(); Check("selection", d.Box, "hi שלום מה"); Check("selection switches layout", d.On.ToString(), "He");
        d.Clear(Lang.En); d.Readable = false; d.Selection = "akuo nv"; await d.DoubleTap(); Check("selection that has to be copied", d.Box, "שלום מה");
        d.Clear(Lang.En); d.IsText = false; d.Selection = "akuo nv"; await d.DoubleTap(); Check("selected on a page that is only for reading", $"{d.Box}{d.Beeps}", "1");
        d.Clear(Lang.En); d.Box = "\u200b"; d.Selection = "akuo nv"; d.HidesSelection = true; await d.DoubleTap(); Check("selection in a box that shows nothing", d.Box, "\u200bשלום מה");
        d.Clear(Lang.En); d.Selection = "akuo\r\nnv"; await d.DoubleTap(); Check("lines are pasted, not typed", d.Box + d.Clipboard, "שלום\r\nמהשלום\r\nמה");
        d.Clear(Lang.En); d.ClipboardTaken = true; d.Box = "hi "; d.Selection = "akuo\r\nnv"; await d.DoubleTap(); Check("nothing is lost when the clipboard is taken", $"{d.Box}{d.Selection}", "hi akuo\r\nnv");
        string much = string.Join(" ", Enumerable.Repeat("akuo nv eurv", 50)), meant = string.Join(" ", Enumerable.Repeat("שלום מה קורה", 50));
        d.Clear(Lang.En); d.Selection = much; await d.DoubleTap(); Check("a long text is pasted", d.Box, meant);
    }

    // ---- Fixing as the user types

    static async Task Automatic(Desk d)
    {
        d.Settings.Automatic = true;
        d.Clear(Lang.En); await d.Type("שלום מה קורה "); await d.Settle(); Check("automatic: fixed while typing", d.Box, "שלום מה קורה "); Check("automatic: layout switched", d.On.ToString(), "He");
        Check("automatic: the app knows what is on screen", d.App.Session.Text, d.Box);

        d.Clear(Lang.En); await d.Type("בדרך"); await d.Settle(); Check("automatic: waits for a space or a pause", d.Box, "csrl");
        await d.Pause(); Check("automatic: a pause is enough", d.Box, "בדרך");

        d.Clear(Lang.En); d.Box = "pre"; await d.Type("בדרך "); await d.Pause(); Check("automatic: leaves half a word alone", d.Box, "precsrl ");

        d.Clear(Lang.En); d.Box = "see you "; await d.Type("בדרך "); await d.Settle(); Check("automatic: after text that was there", d.Box, "see you בדרך ");

        // The box changed the word by itself when the space came.
        d.Clear(Lang.En); d.OnDelivery = s => { if (s == "nheucn ") { d.OnDelivery = null; d.Box = "Nheucn "; } };
        await d.Type("מיקום "); await d.Pause(); Check("automatic: autocorrected word", d.Box, "מיקום ");

        foreach (string line in new[] { "see you at 8 near the office, bring the docs", "שלחתי לך את הקובץ, תגיד לי מה אתה חושב", "git commit -m \"fix\" && git push", "www.ynet.co.il", "ordered 2 more from NASA and IKEA" })
        {
            d.Clear(line.Any(c => c is >= 'א' and <= 'ת') ? Lang.He : Lang.En); await d.Type(line, 0.004, 0.01); await d.Pause(); Check("automatic: leaves correct text alone", d.Box, line);
        }

        // One fix on the heels of another, the other way. What keeps the first layout in place must not fight the second.
        var layouts = new HashSet<string>();
        for (int i = 0; i < 12; i++)
        {
            d.Clear(Lang.En); await d.Type("איפה אתם ", 0.004, 0.008); await Task.Delay(40 + i * 3); await d.Type("because ", 0.004, 0.008);
            for (int j = 0; j < 40; j++) { await Task.Delay(5); if (d.On == Lang.En) { for (int k = 0; k < 12; k++) { await Task.Delay(5); layouts.Add(d.On.ToString()); } break; } }
            layouts.Add(d.Box);
        }
        Check("automatic: two fixes in a row, the layout stays put", string.Join(" / ", layouts), "En / איפה אתם because ");

        d.Clear(Lang.En); d.MatchesKeyboard = true; d.Lag = 0.03; d.Box = "ok "; await d.Type("איפה אתם "); await d.Settle(0.2); Check("automatic: a box that picks the keyboard by itself", $"{d.Box}{d.On}", "ok איפה אתם He");
        d.On = Lang.En; await Task.Delay(100); Check("automatic: and that does not use up the help with a late language key", d.On.ToString(), "He");

        // The box goes back to the old layout when it gets to our backspaces, and the next key may come before we have noticed.
        var first = new HashSet<string>();
        for (int i = 0; i < 20; i++)
        {
            d.Clear(Lang.He); d.MatchesKeyboard = true; d.Lag = 0.03; d.Box = "אוקיי "; await d.Type("Hi, ", 0.03, 0.03); await Task.Delay(i * 3); await d.Type("can we ", 0.03, 0.03); await d.Settle(0.1); first.Add(d.Box);
        }
        Check("automatic: the first letter after a fix, in a box that picks the keyboard by itself", string.Join(" / ", first), "אוקיי Hi, can we ");

        // Reaching for the language key just as the fix lands.
        d.Clear(Lang.En); await d.Type("איפה אתם "); await d.Settle(); d.On = Lang.En; await Task.Delay(100);
        Check("automatic: a late language key does not undo the switch", d.On.ToString(), "He");
        await Task.Delay(900); d.On = Lang.En; await Task.Delay(100); Check("automatic: later, the language key is theirs", d.On.ToString(), "En");
    }

    static async Task TakenBack(Desk d)
    {
        d.Settings.Automatic = true;
        d.Clear(Lang.En); await d.Type("שלום "); await d.Settle(); Check("automatic: one clear word is enough", d.Box, "שלום ");
        await d.DoubleTap(); Check("automatic: double-tap takes it back", d.Box, "akuo "); Check("automatic: and the layout", d.On.ToString(), "En");
        await d.Type("מה קורה "); await d.Pause(); Check("automatic: then it keeps out of that text", d.Box, "akuo nv eurv ");
        d.Clear(Lang.En); await d.Type("שלום "); await d.Pause(); Check("automatic: and remembers that word", d.Box, "akuo ");
        await d.DoubleTap(); Check("automatic: which can still be flipped by hand", d.Box, "שלום ");
        d.Clear(Lang.En); await d.Type("שלום "); await d.Pause(); Check("automatic: and is then fixed again", d.Box, "שלום ");

        d.Clear(Lang.En); await d.Type("תודה "); await d.Settle(); d.Ctrl(Keys.Z, 44); await d.Settle(); Check("automatic: Ctrl+Z takes it back", d.Box, ",usv "); Check("automatic: Ctrl+Z brings the layout back", d.On.ToString(), "En"); Check("automatic: and lets go of Ctrl", d.StillDown, "");
        await Task.Delay(100); Check("automatic: and it stays", d.On.ToString(), "En");

        d.OnUndo = 0;
        d.Ctrl(Keys.Z, 44); await d.Settle(); Check("the next Ctrl+Z is for the program", d.OnUndo.ToString(), "1");
        d.Clear(Lang.En); d.OnUndo = 0; await d.Type("לילה "); await d.Settle(); await d.Type("טוב"); d.Ctrl(Keys.Z, 44); await d.Settle(); Check("and so is one after more typing", $"{d.Box} {d.OnUndo}", "לילה טוב 1");
        d.Clear(Lang.En); d.OnUndo = 0; await d.Type("ערב "); await d.Settle(); d.Box = "something else"; d.Ctrl(Keys.Z, 44); await d.Settle(); Check("and one when the text has changed by itself", $"{d.Box} {d.OnUndo} [{d.StillDown}]", "something else 1 []");
        d.Clear(Lang.En); d.Readable = false; await d.Type("שבוע "); await d.Settle(); d.Ctrl(Keys.Z, 44); await d.Settle(); Check("automatic: Ctrl+Z in a program that shows nothing", $"{d.Box}{d.On}", "acug En");
        d.Clear(Lang.En); d.OnUndo = 0; await d.Type("אתמול "); await d.Settle(); d.App.Forget(); d.Ctrl(Keys.Z, 44); await d.Settle(); Check("and one in another place", $"{d.Box} {d.OnUndo}", "אתמול  1");

        d.Clear(Lang.En); await d.Type("בבקשה "); await d.Settle(); d.Backspace(); d.Backspace(); await d.Settle(); await d.Type("ה ועוד "); await d.Settle();
        Check("automatic: correcting a letter is not taking it back", d.Box, "בבקשה ועוד ");

        d.Clear(Lang.En); await d.Type("אנחנו "); await d.Settle(); Check("automatic: a word that will be erased", d.Box, "אנחנו ");
        for (int i = 0; i < 6; i++) d.Backspace(); await d.Settle(); await d.Type("how are you "); await d.Pause();
        Check("automatic: erasing a fixed word is not taking it back", d.Box, "how are you ");
        d.Clear(Lang.En); await d.Type("אנחנו "); await d.Settle(); Check("automatic: nor is the word remembered", d.Box, "אנחנו ");
        // Any sooner, the language key would be taken for a late one.
        for (int i = 0; i < 6; i++) d.Backspace(); await Task.Delay(900); d.On = Lang.En; await d.Type("אנחנו "); await d.Pause();
        Check("automatic: until it is typed again the same way", d.Box, "tbjbu ");
        d.Clear(Lang.En); await d.Type("בדרך "); await d.Settle(); Check("automatic: a word that will be erased at once", d.Box, "בדרך ");
        d.Ctrl(Keys.Back, 14); await Task.Delay(900); d.On = Lang.En; await d.Type("בדרך "); await d.Pause(); Check("automatic: and typed again the same way", d.Box, "csrl ");
    }

    /// Keys pressed or held while the text is being replaced.
    static async Task HeldKeys(Desk d)
    {
        d.Settings.Automatic = true;
        var ends = new HashSet<string>();
        for (int i = 0; i < 10; i++) { d.Clear(Lang.En); d.Readable = false; await d.Type("מחכים לך ", 0.001, 0.002); await Task.Delay(10); d.Enter(); await d.Settle(0.1); ends.Add(d.Box); }
        Check("automatic: Enter waits for the fix, ten times", string.Join(" / ", ends), "מחכים לך \n");

        d.Clear(Lang.En); d.Readable = false; await d.Type("מחכים לךך"); d.Backspace(); await d.Type(" "); await d.Pause(); Check("automatic: Backspace keeps its place", d.Box, "מחכים לך ");

        // With Ctrl down, our backspaces would take whole words.
        foreach (var (name, key, scan) in new[] { ("Shift", Keys.LShiftKey, 42), ("Ctrl", Keys.LControlKey, 29), ("Alt", Keys.LMenu, 56), ("Win", Keys.LWin, 91) })
        {
            d.Clear(Lang.En); d.SwitchLag = 0.05; await d.Type("אני כבר "); await d.Settle(); d.On = Lang.En; d.App.Forget(); d.Box = "";
            await d.Type("אני מגיע"); await d.Settle();
            await Task.Delay(450);
            d.KeyDown(key, scan); await Task.Delay(300); d.KeyUp(key, scan); await d.Settle();
            Check($"automatic: {name} held does not spoil it", d.Box is "אני מגיע" or "tbh ndhg" ? "whole" : d.Box, "whole"); Check($"automatic: {name} is let go in the end", d.StillDown, "");
        }

        // Ctrl goes down just as the fix begins.
        for (int i = 0; i < 8; i++)
        {
            d.Clear(Lang.En); d.Lag = 0.01; d.SwitchLag = 0.02; await d.Type("מחכים לך ", 0.005, 0.01);
            await Task.Delay(i); d.KeyDown(Keys.LControlKey, 29); await Task.Delay(20); d.KeyUp(Keys.LControlKey, 29); await d.Settle(0.1);
            Check($"automatic: Ctrl pressed {i} ms into a fix", d.Box, "מחכים לך "); Check("and let go", d.StillDown, "");
        }

        // Shortcuts pressed meanwhile still arrive as shortcuts.
        d.Clear(Lang.En); d.SwitchLag = 0.08; await d.Type("מחכים לך ", 0.005, 0.01); d.Clipboard = "!"; d.Ctrl(Keys.V, 47); await d.Settle(0.1); Check("automatic: Ctrl+V waits its turn", d.Box, "מחכים לך !");

        // Capitals pressed while a fix is under way.
        d.Clear(Lang.He); d.SwitchLag = 0.08; await d.Type("we went to Paris and Rome ", 0.008, 0.015); await d.Settle(); Check("automatic: capitals during a fix", d.Box, "we went to Paris and Rome ");
        Check("nothing left down", d.StillDown, "");
    }

    static async Task Places(Desk d)
    {
        d.Settings.Automatic = true;
        d.Clear(Lang.En); d.IsText = false; await d.Type("מה קורה היום "); await d.Pause(); Check("automatic: not in a list of files", d.Box, "nv eurv vhuo ");
        await d.DoubleTap(); Check("pressing still works in a list of files", d.Box, "מה קורה היום ");
        d.Clear(Lang.En); d.Program = "windowsterminal"; await d.Type("מה קורה היום "); await d.Pause(); Check("automatic: not in a terminal", d.Box, "nv eurv vhuo ");
        await d.DoubleTap(); Check("pressing still works in a terminal", d.Box, "מה קורה היום ");

        d.Clear(Lang.En); d.Program = "windowsterminal"; d.Box = "C:\\>"; await d.DoubleTap(); Check("the prompt of a terminal is not the user's", $"{d.Box}{d.Beeps}", "C:\\>1");

        d.Settings.SetQuiet(new Target("test", null), true); d.Clear(Lang.En); await d.Type("מה קורה היום "); await d.Pause(); Check("automatic: not where the user said", d.Box, "nv eurv vhuo ");
        d.Settings.SetQuiet(new Target("test", null), false); d.Settings.SetQuiet(new Target("code", null), false);
        d.Clear(Lang.En); d.Program = "code"; await d.Type("מה קורה היום "); await d.Settle(); Check("automatic: in an editor the user allowed", d.Box, "מה קורה היום ");

        d.Settings.Automatic = false; d.Clear(Lang.En); await d.Type("מה קורה היום "); await d.Pause(); Check("automatic: off means off", d.Box, "nv eurv vhuo "); d.Settings.Automatic = true;

        d.Clear(Lang.En); d.Password = true; await d.Type("מה קורה היום "); await d.Pause(); await d.DoubleTap();
        Check("passwords are left alone and not remembered", d.Box + d.App.Session.IsEmpty, "nv eurv vhuo True");
        // On to an ordinary box, as with Tab.
        d.Tap(Keys.Tab, 15); await d.Settle(); d.Password = false; d.Box = ""; await d.Type("שלום לך "); await d.Settle(); Check("and the box after it works", d.Box, "שלום לך ");
        d.Clear(Lang.En); d.Password = true; d.KnowsPassword = false; await d.Type("מה קורה היום "); await d.Pause(); Check("automatic: a password box found out late", d.Box, "nv eurv vhuo ");

        // A box that takes its time to say that it is for a password.
        d.Clear(Lang.En); d.Password = true; d.Readable = false; d.AnswersLate = 0.9; await d.Type("מה קורה היום "); await d.Pause(); await Task.Delay(500); Check("automatic: nothing is changed before we know", d.Box, "nv eurv vhuo ");
        d.Clear(Lang.En); d.AnswersLate = 0.5; await d.Type("מה קורה היום "); Check("automatic: waits for the answer", d.Box, "nv eurv vhuo "); await Task.Delay(500); await d.Settle(); Check("automatic: and goes on after it", d.Box, "מה קורה היום ");

        // Trouble in the middle of it must not leave the keyboard held or the app dead.
        d.Clear(Lang.En); d.Breaks = true; await d.Type("מה קורה היום "); await d.DoubleTap(); await d.Type("א"); await d.Settle(); Check("trouble leaves the text as it was", d.Box, "nv eurv vhuo t");
        d.Clear(Lang.En); await d.Type("מה קורה היום "); await d.Settle(); Check("and the app alive", d.Box, "מה קורה היום ");

        // Clicking away while we are about to change something.
        d.Clear(Lang.En); d.TellsLate = 0.05; await d.Type("מה קורה"); await d.Type(" ", 0.0001, 0.0002); d.App.HearClick(); d.Box = ""; await d.Pause(); Check("automatic: not after a click elsewhere", d.Box is "" or " " ? "" : d.Box, "");
    }

    static async Task CapsLock(Desk d)
    {
        d.Clear(Lang.He); d.Caps = true; await d.Type("שלום מה קורה"); await d.Settle(); Check("Caps Lock on the Hebrew layout", d.Box, "AKUO NV EURV");
        await d.DoubleTap(); Check("Caps Lock: fixed", $"{d.Box} {d.Caps} {d.On}", "שלום מה קורה False He");
        await d.Type(" אחי"); await d.Settle(); Check("Caps Lock: and the next word is right", d.Box, "שלום מה קורה אחי");
        d.Clear(Lang.He); d.Caps = true; await d.Type("שלום"); await d.DoubleTap(); await d.DoubleTap(); Check("Caps Lock: taken back, and on again", $"{d.Box} {d.Caps}", "AKUO True");
        d.Clear(Lang.En); d.Caps = true; await d.Type("שלום"); await d.DoubleTap(); Check("Caps Lock on the English layout", $"{d.Box} {d.Caps} {d.On}", "שלום False He");
        d.Clear(Lang.En); await d.Type("שלום"); await d.DoubleTap(); d.Caps = true; await d.DoubleTap(); Check("Caps Lock turned on since is the user's own", $"{d.Box} {d.Caps}", "akuo True");

        d.Settings.Automatic = true;
        d.Clear(Lang.He); d.Caps = true; await d.Type("שלום מה קורה אחי "); await d.Settle(); Check("automatic: Caps Lock", $"{d.Box}{d.Caps}", "שלום מה קורה אחי False");
        d.Clear(Lang.He); d.Caps = true; await d.Type("תודה "); await d.Settle(); d.Ctrl(Keys.Z, 44); await d.Settle(); Check("automatic: Ctrl+Z brings Caps Lock back", d.Caps.ToString(), "True");
        d.Clear(Lang.He); d.Caps = true; await d.Type("nasa "); await d.Pause(); Check("automatic: capitals meant as capitals", $"{d.Box}{d.Caps}", "NASA True");
    }

    /// Two languages, never switching, in an app that is slow to say what it shows.
    static Func<Desk, Task> TwoLanguages(double late, double switchLag) => async d =>
    {
        d.Settings.Automatic = true; d.Clear(Lang.En); d.TellsLate = late; d.SwitchLag = switchLag;
        int wrong = 0;
        string meant = "";
        foreach (string word in "למה it doesn't open on my phone אז ניסיתי שוב מהמחשב and it was really slow ואז פתאום זה חזר but then the tests broke".Split(' '))
        {
            meant += word + " "; await d.Type(word + " "); await d.Settle(0.12);
            if (d.Box != meant) wrong++;
        }
        await d.Pause();
        Check($"automatic: two languages, never switching, told {late * 1000} ms late", d.Box, meant);
        Check($"automatic: and only {wrong} of 25 words were ever wrong", (wrong <= 4).ToString(), "True");
        d.Clear(Lang.En); d.TellsLate = 99; await d.Type("אנחנו הולכים "); await d.Pause(); Check("automatic: an app that shows nothing, like Google Docs", d.Box, "אנחנו הולכים ");
    };

    /// Someone who types without stopping: nothing may be lost, doubled or out of order.
    static Func<Desk, Task> Nonstop(int seed) => async d =>
    {
        d.Settings.Automatic = true;
        string[] lines = ["אמא אני בדרך תשאירי לי אוכל", "what time does the meeting start tomorrow", "תגיד לו שאני מגיע עוד חמש דקות", "please send me the file before lunch",
            "לא יודע מה קרה לו היום", "Hello Dana, I'll be there in ten minutes", "צריך לעדכן את הגרסה לפני הדמו", "I think we should talk about it later"];
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("ROUNDS"), out int r) ? r : 12, right = 0;
        var random = new Random(int.TryParse(Environment.GetEnvironmentVariable("SEED"), out int s) ? s * 100 + seed : seed);
        for (int i = 0; i < rounds; i++)
        {
            string line = lines[(i + seed * 3) % lines.Length];
            double fast = 0.002 + random.NextDouble() * 0.028;
            d.Clear(line.Any(c => c is >= 'א' and <= 'ת') ? Lang.En : Lang.He);
            d.Lag = new[] { 0, 0.005, 0.02, 0.04 }[random.Next(4)]; d.Readable = random.Next(2) == 0; d.TellsLate = new[] { 0, 0.1, 0.3 }[random.Next(3)]; d.SwitchLag = new[] { 0.001, 0.01, 0.05 }[random.Next(3)]; d.InPlace = d.Readable && d.TellsLate == 0 && random.Next(2) == 0;
            await d.Type(line, fast, fast * 3); await d.Settle();
            if (d.Box != line) await d.Pause();
            string how = $"automatic: seed {seed} round {i}, lag {d.Lag}, readable {d.Readable}, in place {d.InPlace}, told {d.TellsLate} late, switch {d.SwitchLag}, every {fast:F3}";
            Check(how + ": the app knows what is on screen", d.App.Session.Text, d.Box);
            if (d.Box == line) right++; else Check(how, d.Box, line);
            Check(how + ": nothing left down", d.StillDown, "");
        }
        Check("automatic: fast typing comes out whole", $"{right} of {rounds}", $"{rounds} of {rounds}");
    };
}
