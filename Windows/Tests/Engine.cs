using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Hafuch;

/// <summary>The checks in Tests/engine.swift, on this PC's own English and Hebrew layouts.</summary>
static partial class Tests
{
    static int failures, checks;

    static void Check(string name, string? got, string? want)
    {
        lock (typeof(Tests))
        {
            checks++;
            if (got == want) return;
            failures++;
            Console.WriteLine($"FAIL {name}\n   got  {got ?? "null"}\n   want {want ?? "null"}");
        }
    }

    static void Check(string name, int? got, int? want) => Check(name, got?.ToString(), want?.ToString());

    static Model LoadModel()
    {
        using var file = typeof(Tests).Assembly.GetManifestResourceStream("model.bin")!;
        var data = new MemoryStream();
        file.CopyTo(data);
        return new Model(data.ToArray());
    }

    static int Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        List<IntPtr> english = Installed.All(Lang.En), hebrew = Installed.All(Lang.He);
        if (english.Count == 0 || hebrew.Count == 0) { Console.WriteLine("needs an English and a Hebrew keyboard in Windows settings"); return 1; }
        var model = LoadModel();
        foreach (var en in english)
            foreach (var he in hebrew)
            {
                Console.WriteLine($"English {(long)en & 0xFFFFFFFF:X8}, Hebrew {(long)he & 0xFFFFFFFF:X8}");
                var layouts = Installed.Read(en, he);
                Behaviour(layouts, model, en, he);
                Accuracy(layouts, model);
            }
        Taps();
        Combinations();
        foreach (var he in hebrew) AppBehaviour(english[0], he, model);
        Console.WriteLine($"{checks - failures}/{checks} checks pass");
        return failures == 0 ? 0 : 1;
    }

    static void Behaviour(Layouts layouts, Model model, IntPtr englishLayout, IntPtr hebrewLayout)
    {
        var s = new Session(layouts, model);
        string screen = "";

        // Presses the keys someone would press to write `meant`, with `layout` actually active.
        void Type(string meant, Lang layout)
        {
            foreach (var k in layouts.Strokes(meant))
            {
                string shown = k.Literal ? k.Shown : layouts.Printed(k.Code, k.Shift, layout);
                s.Type(k.Code, k.Shift, false, shown, layout);
                screen += shown;
            }
        }
        Edit? Press()
        {
            if (s.Press() is not { } e) return null;
            screen = screen.Remove(screen.Length - e.Delete.Length) + e.Insert;
            return e;
        }
        void Fresh() { s.Reset(); screen = ""; }

        Fresh(); Type("שלום מה קורה", Lang.En);
        Check("typed on the wrong layout", screen, "akuo nv eurv");
        Check("switches layout", Press()?.Lang.ToString(), "He");
        Check("Hebrew meant", screen, "שלום מה קורה");
        Type(" אחי", Lang.He); Check("keep typing after a fix", screen, "שלום מה קורה אחי");

        Fresh(); Type("Hello, I'm at the Office (now)?", Lang.He); Press();
        Check("capitals and punctuation survive", screen, "Hello, I'm at the Office (now)?");

        Fresh(); Type("let's meet tomorrow at ", Lang.En); Type("הבית של אמא", Lang.En);
        string mixed = screen;
        Press(); Check("only the wrong part", screen, "let's meet tomorrow at הבית של אמא");
        Press(); Check("second press takes everything", screen.Substring(screen.Length - 11), "הבית של אמא");
        Check("second press has no English left", screen.Contains("meet").ToString(), "False");
        Check("third press restores layout", Press()?.Lang.ToString(), "En");
        Check("third press restores text", screen, mixed);

        Fresh(); Type("אני עובד עם ", Lang.He); Type("שלום", Lang.En); Press();
        Check("switching layout on purpose is a boundary", screen, "אני עובד עם שלום");
        Fresh(); Type("הקוד ב", Lang.He); Type("בדיקה", Lang.En); Press();
        Check("boundary inside a word", screen, "הקוד בבדיקה");

        Fresh(); Type("שלום", Lang.En); s.Type(57, false, false, " ", Lang.He); screen += " ";
        Press(); Check("switched by hand first, then pressed", screen, "שלום ");

        Fresh(); Type("שלוםם", Lang.En); s.Backspace(); screen = screen.Remove(screen.Length - 1); Press();
        Check("backspace is tracked", screen, "שלום");
        Fresh(); Type("שלום עולם", Lang.En); s.DeleteWord(); screen = "akuo "; Press();
        Check("Ctrl+Backspace is tracked", screen, "שלום ");

        Fresh();
        foreach (var k in layouts.Strokes("שלום מה קורה אחי"))
        {
            string shown = Installed.Prints(k.Code, false, true, hebrewLayout);
            s.Type(k.Code, false, true, shown, Lang.He);
            screen += shown;
        }
        Check("Caps Lock on the Hebrew layout types capitals", screen, "AKUO NV EURV TJH");
        var fixedCaps = Press(); Check("Caps Lock on the Hebrew layout", screen, "שלום מה קורה אחי");
        Check("and Caps Lock should go off", fixedCaps?.Caps.ToString(), "True");
        Check("taking it back remembers Caps Lock", Press() is { Caps: true, Lang: Lang.En } ? screen : "no", "AKUO NV EURV TJH");

        // Shift with Caps Lock: Hebrew on the Hebrew layout, small letters on the English one.
        void TypeShiftCaps(string meant, Lang layout)
        {
            foreach (var k in layouts.Strokes(meant))
            {
                string shown = k.IsSpace ? " " : Installed.Prints(k.Code, true, true, layout == Lang.He ? hebrewLayout : englishLayout);
                s.Type(k.Code, !k.IsSpace, true, shown, layout);
                screen += shown;
            }
        }
        Fresh(); TypeShiftCaps("אני בדרך", Lang.He);
        Check("Shift with Caps Lock types Hebrew", screen, "אני בדרך");
        Check("and is known to be Hebrew", s.Strokes.Any(k => k.Lang != Lang.He || k.Literal).ToString(), "False");
        Check("which is not fixed unasked", s.AutomaticFix(paused: true) == null ? "left alone" : "changed", "left alone");
        Fresh(); TypeShiftCaps("see you there", Lang.He); Press();
        Check("English meant, on Hebrew with Shift and Caps Lock", screen, "see you there");
        Fresh(); TypeShiftCaps("אני בדרך", Lang.En);
        Check("Shift with Caps Lock types small letters on English", screen, "tbh csrl");
        Press(); Check("Hebrew meant, on English with Shift and Caps Lock", screen, "אני בדרך");

        // Capitals look the same from both layouts. A fix that changes nothing on screen would only switch the keyboard.
        foreach (string capitals in new[] { "NASA ", "USB ", "OK ", "API ", "HELLO THERE " })
        {
            Fresh(); Type(capitals, Lang.He);
            Check("capitals typed on the Hebrew layout are left alone: " + capitals, s.AutomaticFix(paused: false)?.Edit.Insert, null);
        }

        // Fixed after the first word, with Caps Lock turned off from there on.
        Fresh();
        bool capsOn = true;
        var active = Lang.He;
        foreach (var k in layouts.Strokes("שלום מה קורה אחי "))
        {
            string shown = Installed.Prints(k.Code, false, capsOn, active == Lang.He ? hebrewLayout : englishLayout);
            s.Type(k.Code, false, capsOn, shown, active);
            if (k.IsSpace && s.AutomaticFix(paused: false) is { } fix) { s.Accept(fix); active = fix.Edit.Lang; if (fix.Edit.Caps) capsOn = false; }
        }
        Check("Caps Lock, fixed as you type", s.Text, "שלום מה קורה אחי ");
        Check("with Caps Lock off by then", capsOn.ToString(), "False");

        Fresh(); Type("שלום 👋 עולם", Lang.En); Press(); Check("emoji passes through", screen, "שלום 👋 עולם");

        Check("selection", s.Press("akuo nv eurv")?.Insert, "שלום מה קורה");
        Check("selection again reverts", s.Press()?.Insert, "akuo nv eurv");
        Check("selection, other way", s.Press(string.Concat(layouts.Strokes("hello world").Select(k => layouts.Printed(k.Code, k.Shift, Lang.He))))?.Insert, "hello world");
        Check("selection keeps correct words", s.Press("היי אחי nv eurv")?.Insert, "היי אחי מה קורה");
        Check("selection with lines", s.Press("akuo\r\nnv")?.Insert, "שלום\r\nמה");
        Check("selection of digits", s.Press("123")?.Insert, null);

        const string messy = "cshev tjs urtaubv כןרדא אקדא first test בדיקה ראשונה", tidy = "בדיקה אחד וראשונה first test first test בדיקה ראשונה";
        Check("mistakes in both directions, selected", s.Press(messy)?.Insert, tidy);
        Fresh(); s.Load(messy); screen = messy; Press();
        Check("mistakes in both directions, before the caret", screen, tidy);
        Check("a selection with nothing wrong flips anyway", s.Press("hello")?.Insert, "יקךךם");

        Fresh(); Type("שלום מה", Lang.En); Type(" קורה אחי", Lang.He); Press();
        Check("typed wrong, switched, carried on", screen, "שלום מה קורה אחי");
        Fresh(); Type("Dana and Tom", Lang.He); Type(" said hi", Lang.En); Press();
        Check("capitals point to English", screen, "Dana and Tom said hi");
        Fresh(); Type("תריץ ", Lang.He); Type("npm install ", Lang.En); Type("על השרת ", Lang.He); Type("before lunch", Lang.He); Press();
        Check("correct technical words are left alone", screen, "תריץ npm install על השרת before lunch");

        // The same keys spell "do" and גם, "to" and אם, "go" and עם. Only the words around them tell which was meant.
        Fresh(); Type("יש לי שאלה, ", Lang.He); Type("do you have time", Lang.He); Press();
        Check("a word that is real in both languages, English meant", screen, "יש לי שאלה, do you have time");
        Fresh(); Type("let me know ", Lang.En); Type("אם אתה בא", Lang.En); Press();
        Check("a word that is real in both languages, Hebrew meant", screen, "let me know אם אתה בא");

        // Two languages and never a switch. Each change may take a word or two to notice, no more.
        const string bothWays = "למה זה it doesn't open on my phone אז ניסיתי שוב מהמחשב and it was really slow. maybe the server is down ואז פתאום זה חזר, אז לא נגעתי בזה but then the tests broke ";
        Fresh();
        var on = Lang.En;
        string meant = "";
        int late = 0;
        foreach (var k in layouts.Strokes(bothWays))
        {
            meant += k.Shown;
            s.Type(k.Code, k.Shift, false, layouts.Printed(k.Code, k.Shift, on), on);
            if (!k.IsSpace) continue;
            if (s.AutomaticFix(paused: false) is { } fix) { s.Accept(fix); on = fix.Edit.Lang; }
            if (s.Text != meant) late++;
        }
        Check("two languages without switching", s.Text, bothWays);
        Check($"and only {late} of {bothWays.Count(c => c == ' ')} words were ever wrong", (late <= 4).ToString(), "True");

        // A fix taken back is remembered, until the same word is flipped by hand.
        string Auto(string meant, Lang layout = Lang.En, bool goingOn = false)
        {
            if (!goingOn) Fresh();
            Type(meant, layout);
            if (s.AutomaticFix(paused: false) is { } fix) s.Accept(fix);
            return s.Text;
        }
        Check("fixed without asking", Auto("שלום "), "שלום "); s.DeclineFix();
        Check("taken back, so left alone", Auto("שלום "), "akuo ");
        s.Press(); Check("flipped by hand, so fixed again", Auto("שלום "), "שלום ");
        s.Press(); Check("taken back with a press", Auto("שלום "), "akuo ");
        while (s.Press()?.Lang != Lang.En) { }
        Check("flipped by hand and back changes nothing", Auto("שלום "), "akuo ");
        s.Press(); s.DeclineFix(); Check("nor does flipping by hand and undoing it", Auto("שלום "), "akuo ");
        Fresh(); Type("תודה ", Lang.En); s.Press(); Check("nor does flipping another word", Auto("שלום "), "akuo ");
        s.Press("akuo"); Check("flipped in a selection, so fixed again", Auto("שלום "), "שלום ");
        s.Press(); s.Press(); Check("taken back, then wanted after all", Auto("שלום "), "שלום ");

        // Erasing a fixed word may be a change of mind. Typing the same one again is not.
        void Erase(int count) { for (int i = 0; i < count; i++) s.Backspace(); }
        Erase(5); Check("erased to write something else, which is fixed too", Auto("how are you ", Lang.He, goingOn: true), "how are you ");
        Check("and the erased word is not remembered", Auto("שלום "), "שלום ");
        s.DeleteWord(); Check("erased at once to write something else", Auto("תודה ", goingOn: true), "תודה ");
        Auto("שלום "); Erase(5); Check("erased and typed again, so left alone", Auto("שלום ", goingOn: true), "akuo ");
        Check("along with the rest of that text", Auto("תודה ", goingOn: true), "akuo ,usv ");
        Check("and remembered", Auto("שלום "), "akuo ");

        Fresh(); s.Load("I told him akuo nv eurv"); Check("text we never saw typed", s.Press()?.Insert, "שלום מה קורה");
        Fresh(); Check("nothing typed", s.Press()?.Insert, null);

        Check("autocorrected word", Screen.DeletionCount("akuo nv", "x alum nv"), 7);
        Check("autocorrect changed length", Screen.DeletionCount("akuo", "hi akuos"), 5);
        Check("a slow app is behind by a few keys", Screen.DeletionCount("akuo nv", "hi akuo "), 7);
        Check("a slow app has not shown the space yet", Screen.DeletionCount("akuo ", "akuo"), 5);
        Check("a browser is behind by more than the fix", Screen.FoundCount("akuo ", "see you at the off", "see you at the office "), 5);
        Check("a browser still shows what was there before the last fix", Screen.FoundCount("ןא ", "knv", "למה ", "knv "), 3);
        Check("something else is on screen", Screen.FoundCount("akuo ", "Search the web "), null);
        Check("unreadable screen", Screen.DeletionCount("akuo", "\u200b"), 4);
        Check("shin with a dot takes two", Screen.DeletionCount("\u05e9\u05c1מ", null), 3);
        Check("no screen", Screen.DeletionCount("akuo nv", null), 7);
        // .NET Framework alone would count several of these wrong.
        foreach (string one in new[] { "👋🏽", "👨‍👩‍👧", "🇮🇱", "❤️", "1️⃣", "e\u0301", "\r\n" }) Check($"one character: {one.Trim()}", Characters.Count(one), 1);
        Check("two flags", Characters.Count("🇮🇱🇺🇸"), 2);
        Check("a direction mark stands alone", Characters.Count("א\u200fב"), 3);
    }

    static void Taps()
    {
        static int Run(Trigger trigger, params (int? Key, bool Down, double Time)[] events)
        {
            var d = new TapDetector(trigger);
            int hits = 0;
            foreach (var (key, down, time) in events)
                if (key is int k) { if (d.Modifier(k, down, othersHeld: false, time)) hits++; } else d.Interrupt();
            return hits;
        }
        const int left = Triggers.LeftShift, right = Triggers.RightShift, ctrl = Triggers.RightCtrl;
        (int?, bool, double)[] twice = [(left, true, 0), (left, false, 0.08), (left, true, 0.2), (left, false, 0.28)];
        Check("double Shift", Run(Trigger.DoubleShift, twice), 1);
        Check("two double Shifts", Run(Trigger.DoubleShift, [.. twice, .. twice.Select(e => (e.Item1, e.Item2, e.Item3 + 0.5))]), 2);
        Check("left then right Shift", Run(Trigger.DoubleShift, (left, true, 0), (left, false, 0.08), (right, true, 0.2), (right, false, 0.28)), 1);
        Check("too slow", Run(Trigger.DoubleShift, (left, true, 0), (left, false, 0.08), (left, true, 0.7), (left, false, 0.8)), 0);
        Check("two capital letters", Run(Trigger.DoubleShift, (left, true, 0), (null, true, 0.05), (left, false, 0.08), (left, true, 0.2), (null, true, 0.22), (left, false, 0.28)), 0);
        Check("letter between taps", Run(Trigger.DoubleShift, (left, true, 0), (left, false, 0.08), (null, true, 0.1), (left, true, 0.2), (left, false, 0.28)), 0);
        Check("right Ctrl alone", Run(Trigger.RightCtrl, (ctrl, true, 0), (ctrl, false, 0.1)), 1);
        Check("right Ctrl shortcut", Run(Trigger.RightCtrl, (ctrl, true, 0), (null, true, 0.05), (ctrl, false, 0.1)), 0);
        const int leftCtrl = Triggers.LeftCtrl;
        Check("double Ctrl", Run(Trigger.DoubleCtrl, (leftCtrl, true, 0), (leftCtrl, false, 0.08), (ctrl, true, 0.2), (ctrl, false, 0.28)), 1);
        Check("copy and paste is not double Ctrl", Run(Trigger.DoubleCtrl, (leftCtrl, true, 0), (null, true, 0.03), (leftCtrl, false, 0.08), (leftCtrl, true, 0.2), (null, true, 0.22), (leftCtrl, false, 0.28)), 0);
        Check("keys of the user's own are no taps", Run(Trigger.Own, twice), 0);
        // A held key repeats on Windows, and the last repeat is always recent.
        Check("right Ctrl held", Run(Trigger.RightCtrl, (ctrl, true, 0), (ctrl, true, 0.5), (ctrl, true, 0.8), (ctrl, false, 0.9)), 0);
    }

    /// The user's own shortcut, as written in the settings file.
    static void Combinations()
    {
        foreach (string good in new[] { "F8", "Shift+F8", "Ctrl+Alt+H", "Win+Ctrl+Alt+Shift+9", "Ctrl+B", "Ctrl+Shift+Z", "Alt+C", "Pause", "Ctrl+Scroll Lock" }) Check($"shortcut {good}", Combination.Parse(good)?.ToString() ?? "no", good);
        foreach (string bad in new[] { "", "H", "Shift+H", "Ctrl+Z", "Ctrl+C", "Alt+F4", "Ctrl+", "Alt+Ctrl+H", "Ctrl+Ctrl+H", "Ctrl+Space", "DoubleShift" }) Check($"not a shortcut: {bad}", Combination.Parse(bad)?.ToString() ?? "no", "no");

        string file = Path.Combine(Path.GetTempPath(), $"hafuch-tests-{Process.GetCurrentProcess().Id}.txt");
        try
        {
            string Kept(Action<Settings> change) { change(new Settings(file)); var s = new Settings(file); return $"{s.Trigger} {s.Own} {s.Gesture}"; }
            Check("a new file", Kept(s => s.Save()), "DoubleShift  double-tap Shift");
            Check("own keys are kept", Kept(s => s.Own = Combination.Parse("Ctrl+Alt+H")), "Own Ctrl+Alt+H press Ctrl+Alt+H");
            Check("a tap is kept", Kept(s => s.Trigger = Trigger.RightCtrl), "RightCtrl  tap right Ctrl");
            File.WriteAllText(file, "shortcut=Own\n"); Check("a file that makes no sense", Kept(_ => { }), "DoubleShift  double-tap Shift");
        }
        finally { File.Delete(file); }
    }

    /// How often the first press gets the whole line right, for accidents people actually have.
    /// None of these sentences were used to choose the costs in Session.
    static void Accuracy(Layouts layouts, Model model)
    {
        string[] en = ["what time works for you", "no worries bro talk later", "the wifi at my place is down again", "please book a table for four people",
            "my flight lands around nine", "thanks for the birthday wishes", "is anyone home right now", "turn off the lights before you leave",
            "where did you park the car", "she forgot her umbrella again", "can we move the call to noon", "the build failed on GitHub",
            "my phone battery is dying", "pick up some bread on the way", "deploy the docker image to staging", "I need a new laptop charger"];
        string[] he = ["אמא אמרה שהיא תבוא בשישי עם העוגה", "וואלה לא יודע תשאל את דני", "שכחתי את המפתחות בבית שוב", "כמה עולה הכרטיס להופעה",
            "תודה רבה על העזרה", "תגיד לו שאני בדרך", "איפה שמת את המטען של המחשב", "תזכיר לי להתקשר לרופא", "בא לך פיצה הערב",
            "איפה חנית את האוטו", "אפשר להזיז את השיחה לצהריים", "הסוללה של הטלפון נגמרת", "תקנה לחם בדרך הביתה", "מזל טוב ליום ההולדת",
            "הכלב נבח כל הלילה", "צריך לעדכן את הגרסה לפני הדמו"];
        ulong seed = 4242;
        int Random(int n) { seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17; return (int)(seed % (ulong)n); }
        (string Text, Lang Layout) Part(Lang meant, bool wrong, int most)
        {
            string[] all = meant == Lang.En ? en : he, words = all[Random(all.Length)].Split(' ');
            int n = 1 + Random(Math.Min(most, words.Length)), at = Random(words.Length - n + 1);
            return (string.Join(" ", words, at, n), wrong ? meant.Other() : meant);
        }
        (string Name, int AtLeast, Func<Lang, (string Text, Lang Layout)[]> Make)[] kinds =
        [
            ("whole message wrong", 98, l => [Part(l, true, 6)]),
            ("right, then forgot to switch", 95, l => [Part(l, false, 5), Part(l.Other(), true, 4)]),
            ("wrong, switched, carried on", 95, l => [Part(l, true, 4), Part(l, false, 4)]),
            ("correct mixed text, wrong end", 90, l => [Part(l, false, 3), Part(l.Other(), false, 3), Part(l, false, 3), Part(l.Other(), true, 3)]),
        ];
        foreach (var (name, atLeast, make) in kinds)
        {
            int right = 0;
            double slowest = 0;
            for (int i = 0; i < 1000; i++)
            {
                var parts = make(i % 2 == 0 ? Lang.En : Lang.He);
                var s = new Session(layouts, model);
                for (int j = 0; j < parts.Length; j++)
                    foreach (var k in layouts.Strokes((j > 0 ? " " : "") + parts[j].Text))
                        s.Type(k.Code, k.Shift, false, layouts.Printed(k.Code, k.Shift, parts[j].Layout), parts[j].Layout);
                var clock = Stopwatch.StartNew();
                s.Press();
                slowest = Math.Max(slowest, clock.Elapsed.TotalMilliseconds);
                if (s.Text == string.Join(" ", parts.Select(p => p.Text))) right++;
            }
            checks++;
            bool passed = right >= atLeast * 10;
            if (!passed) failures++;
            Console.WriteLine($"{(passed ? "ok  " : "FAIL")} {name}: {right / 10.0:F1}% (needs {atLeast}%), slowest {slowest:F1} ms");
        }
    }
}
