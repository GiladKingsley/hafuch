import Foundation

@main struct Tests {
    static var failures = 0, checks = 0
    static func check(_ name: String, _ got: String, _ want: String) {
        checks += 1
        if got != want { failures += 1; print("FAIL \(name)\n   got  \(got)\n   want \(want)") }
    }

    static func main() throws {
        guard let layouts = Layouts() else { fatalError("needs an English and a Hebrew layout enabled") }
        let model = try Model(contentsOf: URL(fileURLWithPath: CommandLine.arguments[1]))
        let s = Session(layouts: layouts, model: model)
        var screen = ""

        // Presses the keys someone would press to write `meant`, with `layout` actually active.
        func type(_ meant: String, layout: Lang) {
            for k in layouts.strokes(from: meant) {
                let shown = k.literal ? k.shown : layouts.printed(k.code, shift: k.shift, on: layout)
                s.type(code: k.code, shift: k.shift, caps: false, shown: shown, current: layout)
                screen += shown
            }
        }
        func press() -> Edit? {
            guard let e = s.press() else { return nil }
            screen.unicodeScalars.removeLast(e.delete.unicodeScalars.count)
            screen += e.insert
            return e
        }
        func fresh() { s.reset(); screen = "" }

        fresh(); type("שלום מה קורה", layout: .en)
        check("typed on the wrong layout", screen, "akuo nv eurv")
        check("switches layout", press()?.lang.rawValue ?? "nil", "he")
        check("Hebrew meant", screen, "שלום מה קורה")
        type(" אחי", layout: .he); check("keep typing after a fix", screen, "שלום מה קורה אחי")

        fresh(); type("Hello, I'm at the Office (now)?", layout: .he); _ = press()
        check("capitals and punctuation survive", screen, "Hello, I'm at the Office (now)?")

        fresh(); type("let's meet tomorrow at ", layout: .en); type("הבית של אמא", layout: .en)
        let mixed = screen
        _ = press(); check("only the wrong part", screen, "let's meet tomorrow at הבית של אמא")
        _ = press(); check("second press takes everything", String(screen.suffix(11)), "הבית של אמא")
        check("second press has no English left", String(screen.contains("meet")), "false")
        check("third press restores layout", press()?.lang.rawValue ?? "nil", "en")
        check("third press restores text", screen, mixed)

        fresh(); type("אני עובד עם ", layout: .he); type("שלום", layout: .en); _ = press()
        check("switching layout on purpose is a boundary", screen, "אני עובד עם שלום")
        fresh(); type("הקוד ב", layout: .he); type("בדיקה", layout: .en); _ = press()
        check("boundary inside a word", screen, "הקוד בבדיקה")

        fresh(); type("שלום", layout: .en); s.type(code: 49, shift: false, caps: false, shown: " ", current: .he); screen += " "
        _ = press(); check("switched by hand first, then pressed", screen, "שלום ")

        fresh(); type("שלוםם", layout: .en); s.backspace(); screen.removeLast(); _ = press()
        check("backspace is tracked", screen, "שלום")
        fresh(); type("שלום עולם", layout: .en); s.deleteWord(); screen = "akuo "; _ = press()
        check("option-backspace is tracked", screen, "שלום ")

        // Caps Lock on the Hebrew layout prints lowercase English.
        fresh(); s.type(code: 0, shift: false, caps: true, shown: "a", current: .he); screen = "a"; _ = press()
        check("caps lock on Hebrew", screen, "ש")

        fresh(); type("שלום 👋 עולם", layout: .en); _ = press(); check("emoji passes through", screen, "שלום 👋 עולם")

        check("autocorrected word", String(deletionCount(typed: "akuo nv", onScreen: "x alum nv")), "7")
        check("autocorrect changed length", String(deletionCount(typed: "akuo", onScreen: "hi akuos")), "5")
        check("a slow app is behind by a few keys", String(deletionCount(typed: "akuo nv", onScreen: "hi akuo ")), "7")
        check("a slow app has not shown the space yet", String(deletionCount(typed: "akuo ", onScreen: "akuo")), "5")
        check("a browser is behind by more than the fix", foundCount(typed: "akuo ", onScreen: "see you at the off", after: "see you at the office ").map(String.init) ?? "nil", "5")
        check("a browser still shows what was there before the last fix", foundCount(typed: "ןא ", onScreen: "knv", after: "למה ", replaced: "knv ").map(String.init) ?? "nil", "3")
        check("something else is on screen", foundCount(typed: "akuo ", onScreen: "Search the web ").map(String.init) ?? "nil", "nil")
        check("unreadable screen", String(deletionCount(typed: "akuo", onScreen: "\u{200b}")), "4")
        check("shin with a dot takes two", String(deletionCount(typed: "\u{5e9}\u{5c1}מ", onScreen: nil)), "3")
        check("emoji takes one", String(deletionCount(typed: "👋🏽", onScreen: nil)), "1")
        check("no screen", String(deletionCount(typed: "akuo nv", onScreen: nil)), "7")

        check("selection", s.press(selection: "akuo nv eurv")?.insert ?? "nil", "שלום מה קורה")
        check("selection again reverts", s.press()?.insert ?? "nil", "akuo nv eurv")
        check("selection, other way", s.press(selection: "יקךךם ׳םרךג")?.insert ?? "nil", "hello world")
        check("selection keeps correct words", s.press(selection: "היי אחי nv eurv")?.insert ?? "nil", "היי אחי מה קורה")
        check("selection with lines", s.press(selection: "akuo\nnv")?.insert ?? "nil", "שלום\nמה")
        check("selection of digits", s.press(selection: "123")?.insert ?? "nil", "nil")

        let messy = "cshev tjs urtaubv כןרדא אקדא first test בדיקה ראשונה", tidy = "בדיקה אחד וראשונה first test first test בדיקה ראשונה"
        check("mistakes in both directions, selected", s.press(selection: messy)?.insert ?? "nil", tidy)
        fresh(); s.load(textBeforeCaret: messy); screen = messy; _ = press()
        check("mistakes in both directions, before the caret", screen, tidy)
        check("a selection with nothing wrong flips anyway", s.press(selection: "hello")?.insert ?? "nil", "יקךךם")

        fresh(); type("שלום מה", layout: .en); type(" קורה אחי", layout: .he); _ = press()
        check("typed wrong, switched, carried on", screen, "שלום מה קורה אחי")
        fresh(); type("Dana and Tom", layout: .he); type(" said hi", layout: .en); _ = press()
        check("capitals point to English", screen, "Dana and Tom said hi")
        fresh(); type("תריץ ", layout: .he); type("npm install ", layout: .en); type("על השרת ", layout: .he); type("before lunch", layout: .he); _ = press()
        check("correct technical words are left alone", screen, "תריץ npm install על השרת before lunch")

        // The same keys spell "do" and גם, "to" and אם, "go" and עם. Only the words around them tell which was meant.
        fresh(); type("יש לי שאלה, ", layout: .he); type("do you have time", layout: .he); _ = press()
        check("a word that is real in both languages, English meant", screen, "יש לי שאלה, do you have time")
        fresh(); type("let me know ", layout: .en); type("אם אתה בא", layout: .en); _ = press()
        check("a word that is real in both languages, Hebrew meant", screen, "let me know אם אתה בא")

        // Two languages and never a switch. Each change may take a word or two to notice, no more.
        let bothWays = "למה זה it doesn't open on my phone אז ניסיתי שוב מהמחשב and it was really slow. maybe the server is down ואז פתאום זה חזר, אז לא נגעתי בזה but then the tests broke "
        fresh(); var on = Lang.en, meant = "", late = 0
        for k in layouts.strokes(from: bothWays) {
            meant += k.shown
            s.type(code: k.code, shift: k.shift, caps: false, shown: layouts.printed(k.code, shift: k.shift, on: on), current: on)
            guard k.isSpace else { continue }
            if let fix = s.automaticFix(paused: false) { s.accept(fix); on = fix.edit.lang }
            if s.strokes.map(\.shown).joined() != meant { late += 1 }
        }
        check("two languages without switching", s.strokes.map(\.shown).joined(), bothWays)
        check("and only \(late) of \(bothWays.count { $0 == " " }) words were ever wrong", String(late <= 4), "true")

        // A fix taken back is remembered, until the same word is flipped by hand.
        func auto(_ meant: String, on layout: Lang = .en, goingOn: Bool = false) -> String {
            if !goingOn { fresh() }
            type(meant, layout: layout)
            if let fix = s.automaticFix(paused: false) { s.accept(fix) }
            return s.strokes.map(\.shown).joined()
        }
        check("fixed without asking", auto("שלום "), "שלום "); s.declineFix()
        check("taken back, so left alone", auto("שלום "), "akuo ")
        _ = s.press(); check("flipped by hand, so fixed again", auto("שלום "), "שלום ")
        _ = s.press(); check("taken back with a press", auto("שלום "), "akuo ")
        while s.press()?.lang != .en {}; check("flipped by hand and back changes nothing", auto("שלום "), "akuo ")
        _ = s.press(); s.declineFix(); check("nor does flipping by hand and undoing it", auto("שלום "), "akuo ")
        fresh(); type("תודה ", layout: .en); _ = s.press(); check("nor does flipping another word", auto("שלום "), "akuo ")
        _ = s.press(selection: "akuo"); check("flipped in a selection, so fixed again", auto("שלום "), "שלום ")
        _ = s.press(); _ = s.press(); check("taken back, then wanted after all", auto("שלום "), "שלום ")

        // Erasing a fixed word may be a change of mind. Typing the same one again is not.
        func erase(_ count: Int) { for _ in 0..<count { s.backspace() } }
        erase(5); check("erased to write something else, which is fixed too", auto("how are you ", on: .he, goingOn: true), "how are you ")
        check("and the erased word is not remembered", auto("שלום "), "שלום ")
        s.deleteWord(); check("erased at once to write something else", auto("תודה ", goingOn: true), "תודה ")
        _ = auto("שלום "); erase(5); check("erased and typed again, so left alone", auto("שלום ", goingOn: true), "akuo ")
        check("along with the rest of that text", auto("תודה ", goingOn: true), "akuo ,usv ")
        check("and remembered", auto("שלום "), "akuo ")

        fresh(); s.load(textBeforeCaret: "I told him akuo nv eurv"); check("text we never saw typed", s.press()?.insert ?? "nil", "שלום מה קורה")
        fresh(); check("nothing typed", s.press()?.insert ?? "nil", "nil")

        try taps()
        combinations(layouts)
        print("\(checks - failures)/\(checks) behaviour checks pass")
        accuracy(layouts, model)
        exit(failures == 0 ? 0 : 1)
    }

    static func taps() throws {
        func run(_ trigger: Trigger, _ events: [(UInt16?, Bool, Double)]) -> Int {
            var d = TapDetector(trigger: trigger), hits = 0
            for (code, down, t) in events {
                if let code { if d.modifier(code, down: down, othersHeld: false, at: t) { hits += 1 } } else { d.interrupt() }
            }
            return hits
        }
        let double: [(UInt16?, Bool, Double)] = [(56, true, 0), (56, false, 0.08), (56, true, 0.2), (56, false, 0.28)]
        check("double shift", String(run(.doubleShift, double)), "1")
        check("two double shifts", String(run(.doubleShift, double + double.map { ($0.0, $0.1, $0.2 + 0.5) })), "2")
        check("left then right shift", String(run(.doubleShift, [(56, true, 0), (56, false, 0.08), (60, true, 0.2), (60, false, 0.28)])), "1")
        check("too slow", String(run(.doubleShift, [(56, true, 0), (56, false, 0.08), (56, true, 0.7), (56, false, 0.8)])), "0")
        check("two capital letters", String(run(.doubleShift, [(56, true, 0), (nil, true, 0.05), (56, false, 0.08), (56, true, 0.2), (nil, true, 0.22), (56, false, 0.28)])), "0")
        check("letter between taps", String(run(.doubleShift, [(56, true, 0), (56, false, 0.08), (nil, true, 0.1), (56, true, 0.2), (56, false, 0.28)])), "0")
        check("right command alone", String(run(.rightCommand, [(54, true, 0), (54, false, 0.1)])), "1")
        check("right command shortcut", String(run(.rightCommand, [(54, true, 0), (nil, true, 0.05), (54, false, 0.1)])), "0")
        check("right command held", String(run(.rightCommand, [(54, true, 0), (54, false, 0.9)])), "0")
    }

    static func combinations(_ layouts: Layouts) {
        for good in ["F8", "⇧F8", "F17", "F20", "⌃⌥H", "⌃⌥⇧⌘9", "⌃C", "⌘B", "⇧⌘Z", "⌥⌘W", "⌘0"] { check("shortcut \(good)", Combination(good)?.description ?? "no", good) }
        for bad in ["", "H", "⇧H", "⌥H", "⌥⇧9", "⌘A", "⌘C", "⌘V", "⌘X", "⌘Z", "⌘Q", "⌘W", "F18", "F19", "⌃⌥F18", "⌃", "⌥⌃H", "⌃⌃H", "⌃-", "⌃ ", "⌃ה", "doubleShift"] {
            check("not a shortcut: \(bad)", Combination(bad)?.description ?? "no", "no")
        }
        // Named after the key, whatever it types now.
        var named = 0
        for code in UInt16(0)...50 {
            let keys = Combination(code: code, flags: .maskControl)
            if keys.isUsable { named += 1; check("the name of key \(code)", keys.description, "⌃" + layouts.printed(code, shift: false, on: .en).uppercased()) }
        }
        check("all letters and digits have one", String(named), "36")
        check("Caps Lock and Fn do not count", Combination(code: 100, flags: [.maskShift, .maskAlphaShift, .maskSecondaryFn]).description, "⇧F8")

        func read(_ kept: String) -> String { Trigger(rawValue: kept).map { "\($0.rawValue): \($0.gesture)" } ?? "none" }
        check("kept by 1.1", read("rightOption"), "rightOption: tap right ⌥ Option")
        check("own keys are kept", read("⌃⌥H"), "⌃⌥H: press ⌃⌥H")
        check("settings that make no sense", read("⌘C") + read("own") + read(""), "nonenonenone")
    }

    /// How often the first press gets the whole line right, for accidents people actually have.
    /// None of these sentences were used to choose the costs in Session.
    static func accuracy(_ layouts: Layouts, _ model: Model) {
        let en = ["what time works for you", "no worries bro talk later", "the wifi at my place is down again", "please book a table for four people",
                  "my flight lands around nine", "thanks for the birthday wishes", "is anyone home right now", "turn off the lights before you leave",
                  "where did you park the car", "she forgot her umbrella again", "can we move the call to noon", "the build failed on GitHub",
                  "my phone battery is dying", "pick up some bread on the way", "deploy the docker image to staging", "I need a new laptop charger"]
        let he = ["אמא אמרה שהיא תבוא בשישי עם העוגה", "וואלה לא יודע תשאל את דני", "שכחתי את המפתחות בבית שוב", "כמה עולה הכרטיס להופעה",
                  "תודה רבה על העזרה", "תגיד לו שאני בדרך", "איפה שמת את המטען של המחשב", "תזכיר לי להתקשר לרופא", "בא לך פיצה הערב",
                  "איפה חנית את האוטו", "אפשר להזיז את השיחה לצהריים", "הסוללה של הטלפון נגמרת", "תקנה לחם בדרך הביתה", "מזל טוב ליום ההולדת",
                  "הכלב נבח כל הלילה", "צריך לעדכן את הגרסה לפני הדמו"]
        var seed: UInt64 = 4242
        func random(_ n: Int) -> Int { seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17; return Int(seed % UInt64(n)) }
        typealias Part = (text: String, layout: Lang)
        func part(_ meant: Lang, wrong: Bool, upTo most: Int) -> Part {
            let all = meant == .en ? en : he, words = all[random(all.count)].split(separator: " ")
            let n = 1 + random(min(most, words.count)), at = random(words.count - n + 1)
            return (words[at..<(at + n)].joined(separator: " "), wrong ? meant.other : meant)
        }
        let kinds: [(name: String, atLeast: Int, make: (Lang) -> [Part])] = [
            ("whole message wrong", 98, { [part($0, wrong: true, upTo: 6)] }),
            ("right, then forgot to switch", 95, { [part($0, wrong: false, upTo: 5), part($0.other, wrong: true, upTo: 4)] }),
            ("wrong, switched, carried on", 95, { [part($0, wrong: true, upTo: 4), part($0, wrong: false, upTo: 4)] }),
            ("correct mixed text, wrong end", 90, { [part($0, wrong: false, upTo: 3), part($0.other, wrong: false, upTo: 3), part($0, wrong: false, upTo: 3), part($0.other, wrong: true, upTo: 3)] }),
        ]
        for kind in kinds {
            var right = 0, slowest = 0.0
            for i in 0..<1000 {
                let parts = kind.make(i % 2 == 0 ? .en : .he), s = Session(layouts: layouts, model: model)
                for (j, p) in parts.enumerated() {
                    for k in layouts.strokes(from: (j > 0 ? " " : "") + p.text) {
                        s.type(code: k.code, shift: k.shift, caps: false, shown: layouts.printed(k.code, shift: k.shift, on: p.layout), current: p.layout)
                    }
                }
                let start = Date(); _ = s.press(); slowest = max(slowest, Date().timeIntervalSince(start))
                if s.strokes.map(\.shown).joined() == parts.map(\.text).joined(separator: " ") { right += 1 }
            }
            let passed = right >= kind.atLeast * 10
            if !passed { failures += 1 }
            print(String(format: "%@ %@: %.1f%% (needs %d%%), slowest %.1f ms", passed ? "ok  " : "FAIL", kind.name, Double(right) / 10, kind.atLeast, slowest * 1000))
        }
    }
}
