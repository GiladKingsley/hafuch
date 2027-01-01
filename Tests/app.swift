import AppKit
import Carbon
import SwiftUI
import WebKit

// Drives the real app with synthetic key events and applies its output to real text boxes in an offscreen window.
@main enum AppTests {
    @MainActor static var failures = 0
    @MainActor static func check(_ name: String, _ got: String, _ want: String) {
        print(got == want ? "ok   \(name)" : "FAIL \(name)\n   got  \(got.debugDescription)\n   want \(want.debugDescription)")
        if got != want { failures += 1 }
    }

    @MainActor static func main() {
        let ns = NSApplication.shared
        ns.setActivationPolicy(.accessory)
        Task { await run(); exit(failures == 0 ? 0 : 1) }
        DispatchQueue.main.asyncAfter(deadline: .now() + 90) { print("timed out"); exit(2) }
        ns.run()
    }

    @MainActor static func run() async {
        nonisolated(unsafe) var sent: [CGEvent] = []
        var layout = "none", shown: [NSWindow] = [], typingOn = Lang.en
        UserDefaults.standard.removeObject(forKey: "trigger")  // in case the last run broke off
        Outside.world = Outside(post: { sent.append($0) }, select: { s in
            layout = Unmanaged<AnyObject>.fromOpaque(TISGetInputSourceProperty(s, kTISPropertyInputSourceID)).takeUnretainedValue() as! String
        }, askForAccess: {}, field: { _ in nil }, destination: { ("test", true) }, frontApp: { nil }, language: { typingOn }, isPassword: { false }, stickyKeys: { false }, hotKey: { _ in }, show: { shown.append($0) })

        let app = Hafuch()
        app.applicationDidFinishLaunching(Notification(name: .init("test")))
        check("without access, opens the settings", shown.map(\.title).joined(), "Hafuch")
        app.window!.close(); _ = app.applicationShouldHandleReopen(.shared, hasVisibleWindows: false)
        check("opening the app again brings them back", "\(shown.count) \(shown.first === shown.last)", "2 false"); app.window!.close()

        func menu() -> String { let menu = NSMenu(); app.menuNeedsUpdate(menu); return menu.items.map { ($0.state == .on ? "✓" : "") + $0.title }.filter { !$0.isEmpty }.joined(separator: " | ") }
        func choose(_ title: String) { let menu = NSMenu(); app.menuNeedsUpdate(menu); menu.performActionForItem(at: menu.indexOfItem(withTitle: title)) }
        let finder = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.finder")[0], name = finder.localizedName!
        Outside.world.frontApp = { finder }; app.settings.automatic = false
        check("menu builds", menu(), "Allow Accessibility Access… | Fix as I Type | Settings… | Quit Hafuch")
        choose("Fix as I Type"); check("menu turns fixing on", menu(), "Allow Accessibility Access… | ✓Fix as I Type | Except in \(name) | Settings… | Quit Hafuch")
        choose("Except in \(name)"); check("and leaves an app out", "\(menu().contains("✓Except in \(name)")) \(app.settings.quietApps.contains { $0.id == "com.apple.finder" })", "true true")
        choose("Except in \(name)"); check("and back in", String(app.settings.isQuiet("com.apple.finder")), "false")
        app.settings.automatic = false; Outside.world.frontApp = { nil }
        let L = app.layouts!
        NSWorkspace.shared.notificationCenter.removeObserver(app.appSwitches!)  // whoever is using this Mac may switch apps

        let window = NSWindow(contentRect: NSRect(x: -9000, y: -9000, width: 400, height: 300), styleMask: .borderless, backing: .buffered, defer: false)
        let text = NSTextView(frame: NSRect(x: 0, y: 150, width: 400, height: 150))
        let web = WKWebView(frame: NSRect(x: 0, y: 0, width: 400, height: 150))
        window.contentView!.addSubview(text); window.contentView!.addSubview(web)
        window.orderBack(nil)
        web.loadHTMLString("<textarea id=t autofocus></textarea><div id=d contenteditable></div>", baseURL: nil)
        while web.isLoading { try? await Task.sleep(for: .milliseconds(20)) }

        func key(_ code: UInt16, _ shown: String, _ flags: CGEventFlags = []) -> CGEvent {
            let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: true)!
            e.flags = flags
            let u = Array(shown.utf16); e.keyboardSetUnicodeString(stringLength: u.count, unicodeString: u)
            return e
        }
        var clock: UInt64 = 1_000_000_000
        func shift(_ down: Bool) {
            let e = CGEvent(keyboardEventSource: nil, virtualKey: 56, keyDown: down)!
            e.type = .flagsChanged; e.flags = down ? .maskShift : []; clock += 80_000_000; e.timestamp = clock
            app.handle(.flagsChanged, e)
        }
        func doubleTap() async {
            clock += 2_000_000_000
            shift(true); shift(false); shift(true); shift(false)
            repeat { try? await Task.sleep(for: .milliseconds(20)) } while app.busy
        }
        /// Presses the keys for `meant` while `on` is active; both the box and the app see them.
        func type(_ meant: String, on: Lang, into box: NSResponder) {
            typingOn = on
            for k in L.strokes(from: meant) {
                let shown = L.printed(k.code, shift: k.shift, on: on), e = key(k.code, shown, k.shift ? .maskShift : [])
                app.handle(.keyDown, e)
                if !shown.isEmpty { box.keyDown(with: NSEvent(cgEvent: e)!) }
            }
        }
        func flush(into box: NSResponder) {
            for e in sent { let n = NSEvent(cgEvent: e)!; if n.type == .keyDown { box.keyDown(with: n) } else { box.keyUp(with: n) } }
            sent = []
        }

        window.makeFirstResponder(text)
        // Most groups spend their time waiting, so test.sh runs them side by side. Without a name, the basics.
        switch ProcessInfo.processInfo.environment["GROUP"] {
        case "automatic": return await automatic(app, text)
        case "nonstop": return await nonstop(app, text)
        case "held": return await heldKeys(app, Desk(app, text))
        case "own": return await ownKeys(app, text)
        case "box": return await tryItBox(app)
        default: break
        }
        func fresh() { text.string = ""; app.session.reset() }

        fresh(); type("שלום מה קורה", on: .en, into: text); check("AppKit: typed wrong", text.string, "akuo nv eurv")
        await doubleTap(); flush(into: text)
        check("AppKit: fixed", text.string, "שלום מה קורה"); check("layout switched", layout, "com.apple.keylayout.Hebrew")
        await doubleTap(); flush(into: text)
        check("AppKit: pressed again, reverted", text.string, "akuo nv eurv"); check("layout switched back", layout, "com.apple.keylayout.ABC")

        fresh(); type("Hello World, this is a longer sentence to split across events!", on: .he, into: text); await doubleTap(); flush(into: text)
        check("AppKit: long text with blank Shift keys", text.string, "Hello World, this is a longer sentence to split across events!")

        // Hebrew Shift+A prints shin plus a dot: two code points, one visible letter. How many backspaces?
        fresh(); type("Anna is here", on: .he, into: text); await doubleTap(); flush(into: text)
        check("AppKit: Shift+A on Hebrew", text.string, "Anna is here")

        fresh(); type("see you at ", on: .en, into: text); type("הבית של אמא", on: .en, into: text); await doubleTap(); flush(into: text)
        check("AppKit: only the wrong part", text.string, "see you at הבית של אמא")

        fresh(); type("akuo", on: .en, into: text); app.handle(.keyDown, key(49, " ", .maskControl)); await doubleTap(); flush(into: text)
        check("Control-Space does not lose the text", text.string, "שלום")

        fresh(); type("שלום", on: .en, into: text); app.handle(.keyDown, key(79, "", [.maskControl, .maskAlternate])); await doubleTap(); flush(into: text)
        check("changing direction with RTL Switch does not lose the text", text.string, "שלום")

        fresh(); type("ab", on: .en, into: text); app.handle(.leftMouseDown, CGEvent(source: nil)!)
        check("a click forgets", String(app.session.isEmpty), "true")
        type("ab", on: .en, into: text); app.handle(.keyDown, key(36, "\r"))
        check("Return forgets", String(app.session.isEmpty), "true")

        let real = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: true)!; real.flags = []
        let lang = Layouts.currentLang(); typingOn = lang; app.handle(.keyDown, real)
        check("reads the live layout (\(lang))", app.session.strokes.first?.shown ?? "nil", lang == .en ? "a" : "ש")

        fresh(); typingOn = .he; app.handle(.keyDown, key(0, "a")); typingOn = .en; app.handle(.keyDown, key(0, "ש"))
        check("letters left over from the other layout", app.session.strokes.map(\.shown).joined(), "שa")

        for (name, id, value) in [("textarea", "t", "value"), ("contenteditable", "d", "innerText")] {
            app.session.reset(); window.makeFirstResponder(web)
            _ = try? await web.evaluateJavaScript("document.getElementById('\(id)').focus()")
            func read() async -> String {
                try? await Task.sleep(for: .milliseconds(400))
                return (try? await web.evaluateJavaScript("document.getElementById('\(id)').\(value)")) as? String ?? "nil"
            }
            type("Anna, שלום", on: .he, into: web); let typed = await read()
            await doubleTap(); await doubleTap(); await doubleTap()
            app.session.reset(); sent = []
            _ = try? await web.evaluateJavaScript("document.getElementById('\(id)').\(value)=''")
            type("שלום מה קורה", on: .en, into: web); await doubleTap(); flush(into: web)
            check("WebKit \(name): fixed (typing reached it: \(!typed.isEmpty))", await read(), "שלום מה קורה")
            _ = try? await web.evaluateJavaScript("document.getElementById('\(id)').\(value)=''")
            app.session.reset(); type("Anna is here", on: .he, into: web); await doubleTap(); flush(into: web)
            check("WebKit \(name): Shift+A on Hebrew", await read(), "Anna is here")
        }
        window.makeFirstResponder(text)
    }

    /// The box in the settings window, both ways of fixing.
    @MainActor static func tryItBox(_ app: Hafuch) async {
        func find(_ view: NSView) -> NSTextField? { (view as? NSTextField).flatMap { $0.isEditable ? $0 : nil } ?? view.subviews.lazy.compactMap(find).first }
        let settings = Settings(); settings.allowed = true
        let window = NSWindow(contentViewController: NSHostingController(rootView: SettingsView(settings: settings) {}))
        window.setFrameOrigin(NSPoint(x: -9000, y: -9000)); window.orderBack(nil)
        try? await Task.sleep(for: .seconds(0.3))
        guard let field = find(window.contentView!), window.makeFirstResponder(field), let box = window.firstResponder as? NSTextView else { return check("settings: has a box to try it in", "no", "yes") }
        let desk = Desk(app, box); var r = Seeded(s: 7)
        desk.clear(.en); await desk.type("שלום מה קורה", every: 0.02...0.03, &r); await desk.settle(); await desk.doubleTap()
        check("settings: double-tap in the box", box.string, "שלום מה קורה")
        check("settings: Hebrew is on the right, and can go on", "\(box.alignment == .right) \(window.firstResponder === box)", "true true")
        window.makeFirstResponder(nil); try? await Task.sleep(for: .seconds(0.1)); check("settings: also once the box is left", String(field.alignment == .right), "true"); window.makeFirstResponder(field)
        app.settings.automatic = true; defer { app.settings.automatic = false }
        desk.clear(.he); await desk.type("see you there ", every: 0.02...0.03, &r); await desk.settle(Hafuch.pauseLength + 0.15)
        check("settings: fixing as you type in the box", box.string, "see you there ")
        check("settings: English is on the left", "\(box.alignment == .left) \(window.firstResponder === box)", "true true")
        func says() -> String { field.placeholderAttributedString?.string ?? field.placeholderString ?? "nothing" }
        check("settings: says what to press", says(), "Type in the wrong language, then double-tap ⇧ Shift")
        settings.trigger = .own(Combination("⌃⌥H")!); try? await Task.sleep(for: .seconds(0.1))
        check("settings: also when that is the user's own choice", says(), "Type in the wrong language, then press ⌃⌥H"); settings.trigger = .doubleShift
    }

    /// Keys the user picked, and the picking.
    @MainActor static func ownKeys(_ app: Hafuch, _ box: NSTextView) async {
        let desk = Desk(app, box), settings = app.settings; var r = Seeded(s: 7)
        defer { settings.picking = false; settings.trigger = .doubleShift }
        let h: UInt16 = 4, f8: UInt16 = 100, both: CGEventFlags = [.maskControl, .maskAlternate]
        func inStep() -> String { box.string == app.session.strokes.map(\.shown).joined() ? box.string : "\(box.string), but known as \(app.session.strokes.map(\.shown).joined())" }

        settings.trigger = .own(Combination("⌃⌥H")!); settings.allowed = false
        check("own keys: without access, they are left to others", desk.hotKey?.description ?? "none", "none")
        desk.clear(.en); await desk.type("שלום מה קורה", every: 0.005...0.01, &r); await desk.settle(); await desk.chord(h, both)
        check("own keys", "\(inStep()) \(desk.layout)", "שלום מה קורה he"); check("own keys: nobody else gets them", "\(desk.reached)", "0")
        await desk.chord(h, both); check("own keys again, reverted", inStep(), "akuo nv eurv")
        await desk.doubleTap(); check("own keys: then Shift is free", inStep(), "akuo nv eurv")
        await desk.chord(h, .maskControl); await desk.chord(h, [.maskControl, .maskAlternate, .maskShift]); check("own keys: others with the same letter still work", "\(desk.reached) \(box.string)", "2 akuo nv eurv")

        desk.clear(.en); await desk.type("שלום", every: 0.005...0.01, &r); await desk.settle(); await desk.chord(h, both, repeats: 20); check("own keys: held down they count once", inStep(), "שלום")
        desk.clear(.en); await desk.type("שלום", every: 0.005...0.01, &r); await desk.settle(); await desk.chord(h, both, repeats: 20, letGo: true); check("own keys: also when the letter is let go last", inStep(), "שלום")
        await desk.type("ה", every: 0.005...0.01, &r); await desk.settle(); check("own keys: and then it is a letter again", inStep(), "שלוםה")

        settings.trigger = .own(Combination("F8")!); Outside.world.stickyKeys = { true }
        desk.clear(.en); await desk.type("שלום", every: 0.005...0.01, &r); await desk.settle(); await desk.chord(f8, .maskSecondaryFn); check("own keys: one on its own, with Sticky Keys too", inStep(), "שלום")
        settings.trigger = .doubleShift; await desk.doubleTap(); check("with Sticky Keys, Shift is left alone", inStep(), "שלום"); Outside.world.stickyKeys = { false }

        // It comes by a quicker way than the letters, and may overtake them.
        settings.trigger = .own(Combination("F8")!); var ends: Set<String> = []
        for lag in [0, 0.01, 0.03] {
            desk.lag = lag; desk.hearsLate = 0.003; desk.clear(.en); for k in app.layouts.strokes(from: "שלום מה") { desk.press(k.code) }; await desk.chord(f8, .maskSecondaryFn); await desk.settle(0.1); ends.insert(inStep())
        }
        check("own keys: pressed right after the last letter", ends.sorted().joined(separator: " / "), "שלום מה"); desk.lag = 0; desk.hearsLate = 0

        // Picking them. These go through the real event queue, but only that of this program.
        func key(_ code: UInt16, _ flags: NSEvent.ModifierFlags = []) -> NSEvent {
            .keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: 0, context: nil, characters: "", charactersIgnoringModifiers: "", isARepeat: false, keyCode: code)!
        }
        let click = NSEvent.mouseEvent(with: .leftMouseDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
        func post(_ event: NSEvent) async { NSApp.postEvent(event, atStart: false); try? await Task.sleep(for: .milliseconds(30)); settings.allowed = true }
        func press(_ code: UInt16, _ flags: NSEvent.ModifierFlags = []) async { await post(key(code, flags)) }
        func pick() { settings.allowed = true; settings.picking = true }
        desk.clear(.en); pick(); check("picking: the present shortcut is off", desk.hotKey?.description ?? "none", "none")
        await press(h); await press(h, .shift); await press(h, .option); await press(8, .command); await press(79); check("picking: keys that will not do", "\(settings.picking) \(settings.trigger.title)", "true F8")
        await press(h, [.control, .option]); check("picking: keys that will", "\(settings.picking) \(settings.trigger.title) \(desk.hotKey?.description ?? "none")", "false ⌃⌥H ⌃⌥H")
        check("picking: kept", Settings().trigger.title, "⌃⌥H")
        pick(); check("picking: nobody else gets the keys, but a click goes on", [key(h), key(12, .command), key(53), key(h, [.control, .option]), click].map { String(app.pick($0)) }.joined(separator: " "), "false false false false true")
        pick(); await press(h, [.control, .option]); check("picking: the present shortcut can be picked again", "\(settings.picking) \(settings.trigger.title)", "false ⌃⌥H")
        pick(); await press(53); check("picking: Esc keeps the old one", "\(settings.picking) \(settings.trigger.title)", "false ⌃⌥H")
        pick(); await post(click); check("picking: so does a click", "\(settings.picking) \(settings.trigger.title)", "false ⌃⌥H")
        pick(); app.windowDidResignKey(Notification(name: .init("test"))); check("picking: and leaving the window", "\(settings.picking) \(settings.trigger.title)", "false ⌃⌥H")
        await press(f8); check("picking: after that, keys are keys", settings.trigger.title, "⌃⌥H")
        settings.trigger = .doubleShift; desk.clear(.en); await desk.type("שלום", every: 0.005...0.01, &r); await desk.settle(); pick(); desk.press(h); await desk.settle(); await desk.doubleTap()
        check("picking: meanwhile Shift does nothing, and letters are not for the text", app.session.strokes.map(\.shown).joined(), "akuo")
    }

    // MARK: Fixing as the user types

    /// Stands in for macOS and the app being typed in: one ordered stream of keys, which reach the text box a little late.
    @MainActor final class Desk {
        let app: Hafuch, box: NSTextView, L: Layouts
        var layout = Lang.en, lag = 0.0, readable = true, place: (app: String?, isText: Bool) = ("test", true)
        var onDelivery: ((String) -> Void)?
        /// How far behind the app is when asked what it shows, as browsers are.
        var tellsLate = 0.0
        /// How long a key takes to get to the app under test.
        var hearsLate = 0.0
        /// Keys reach the app under test with the letters of the layout before, as macOS sometimes sends them after a change.
        var oldLetters = false
        private var shown: [(at: Date, text: String)] = []
        private var told: String { tellsLate == 0 ? box.string : shown.last { $0.at.timeIntervalSinceNow < -tellsLate }?.text ?? "" }
        private nonisolated(unsafe) var stream: [CGEvent] = []
        private nonisolated let lock = NSLock()

        init(_ app: Hafuch, _ box: NSTextView) {
            (self.app, self.box, L) = (app, box, app.layouts)
            Outside.world.post = { [self] e in
                usleep(300)
                nonisolated(unsafe) let e = e
                lock.withLock { stream.append(e) }
                // Like the real listener, which skips only what we typed ourselves.
                if e.type == .keyDown, e.getIntegerValueField(.eventSourceUserData) != Keyboard.mark { DispatchQueue.main.async { MainActor.assumeIsolated { app.handle(.keyDown, e) } } }
            }
            Outside.world.select = { [self] s in MainActor.assumeIsolated { layout = s == L.en ? .en : .he } }
            Outside.world.field = { [self] _ in MainActor.assumeIsolated { readable ? Field(beforeCaret: told) : nil } }
            Outside.world.language = { [self] in MainActor.assumeIsolated { layout } }
            Outside.world.destination = { [self] in MainActor.assumeIsolated { place } }
            Outside.world.hotKey = { [self] in hotKey = $0 }
            Task { while true { await deliver(); try? await Task.sleep(for: .milliseconds(1)) } }
        }
        private func deliver() async {
            let batch = lock.withLock { let all = stream; stream = []; return all }
            guard !batch.isEmpty else { return }
            if lag > 0 { try? await Task.sleep(for: .seconds(lag)) }
            for e in batch where e.type == .keyDown {
                let n = NSEvent(cgEvent: e)!
                if n.characters?.isEmpty == false { box.keyDown(with: n); shown.append((Date(), box.string)); onDelivery?(box.string) }
            }
        }
        /// A physical key, going where a real one would: held back, or to the box and the app.
        func press(_ code: UInt16, shift: Bool = false) {
            let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: true)!, units = Array(([51: "\u{7f}", 36: "\r"][code] ?? L.typed(code, shift: shift, caps: false, on: layout)).utf16)
            e.flags = shift ? .maskShift : []
            // A key that prints nothing cannot be faked: an event without text falls back to the Mac's real layout.
            if units.isEmpty, !app.hold.isHolding { let on = layout; return DispatchQueue.main.async { MainActor.assumeIsolated { self.app.session.type(code: code, shift: shift, caps: false, shown: "", current: on) } } }
            e.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
            if app.hold.keep(e) { return }
            lock.withLock { stream.append(e) }
            // In line behind the keys before it, like the real listener.
            let heard = e.copy()!, old = Array(L.typed(code, shift: shift, caps: false, on: layout.other).utf16)
            if oldLetters, !old.isEmpty, code != 51, code != 36 { heard.keyboardSetUnicodeString(stringLength: old.count, unicodeString: old) }
            DispatchQueue.main.asyncAfter(deadline: .now() + hearsLate) { MainActor.assumeIsolated { self.app.handle(.keyDown, heard) } }
        }
        private(set) var hotKey: Combination?, reached = 0
        /// Keys pressed together. Like macOS, gives a hot key to the app at once, and to no one else until it comes up, though the listener hears it all.
        func chord(_ code: UInt16, _ flags: CGEventFlags, repeats: Int = 0, letGo: Bool = false) async {
            app.settings.allowed = true  // Nobody allowed the tests anything, and the app keeps checking.
            let isHot = hotKey == Combination(code: code, flags: flags); reached = isHot ? 0 : reached + 1
            for i in 0...repeats {
                let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: true)!, text = Array(L.typed(code, shift: false, caps: false, on: layout).utf16)
                e.flags = letGo && i > 0 ? [] : flags; e.setIntegerValueField(.keyboardEventAutorepeat, value: i > 0 ? 1 : 0)
                e.keyboardSetUnicodeString(stringLength: text.count, unicodeString: text)
                if isHot, i == 0 { app.shortcutPressed() }
                DispatchQueue.main.async { MainActor.assumeIsolated { self.app.handle(.keyDown, e) } }
                if repeats > 0 { try? await Task.sleep(for: .milliseconds(10)) }
            }
            repeat { try? await Task.sleep(for: .milliseconds(20)) } while app.busy
            await settle()
        }
        private var clock: UInt64 = 1 << 40
        func doubleTap() async {
            clock += 2_000_000_000
            for down in [true, false, true, false] {
                let e = CGEvent(keyboardEventSource: nil, virtualKey: 56, keyDown: down)!
                e.type = .flagsChanged; e.flags = down ? .maskShift : []; clock += 80_000_000; e.timestamp = clock
                app.handle(.flagsChanged, e)
            }
            repeat { try? await Task.sleep(for: .milliseconds(20)) } while app.busy
            await settle()
        }
        func settle(_ seconds: Double = 0.05) async {
            try? await Task.sleep(for: .seconds(seconds + lag))
            while lock.withLock({ !stream.isEmpty }) { try? await Task.sleep(for: .milliseconds(2)) }
            try? await Task.sleep(for: .seconds(0.01 + lag))
        }
        /// A key held down. The app under test hears every repeat, whatever the box makes of them.
        func hold(_ code: UInt16, repeats: Int, typed: Bool) async {
            press(code)
            for _ in 0..<repeats {
                try? await Task.sleep(for: .milliseconds(5))
                let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: true)!, units = Array(([51: "\u{7f}"][code] ?? L.typed(code, shift: false, caps: false, on: layout)).utf16)
                e.flags = []; e.setIntegerValueField(.keyboardEventAutorepeat, value: 1); e.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
                if typed { lock.withLock { stream.append(e) } }
                let heard = e.copy()!
                DispatchQueue.main.async { MainActor.assumeIsolated { self.app.handle(.keyDown, heard) } }
            }
        }
        /// Types on and on by position, the way someone does who is not looking.
        func type(_ meant: String, every gap: ClosedRange<Double>, _ r: inout some RandomNumberGenerator) async {
            for k in L.strokes(from: meant) {
                press(k.code, shift: k.shift)
                try? await Task.sleep(for: .seconds(Double.random(in: gap, using: &r)))
            }
        }
        func clear(_ lang: Lang) { box.string = ""; shown = []; app.session.reset(); layout = lang }
    }

    struct Seeded: RandomNumberGenerator { var s: UInt64; mutating func next() -> UInt64 { s ^= s << 13; s ^= s >> 7; s ^= s << 17; return s } }

    @MainActor static func automatic(_ app: Hafuch, _ box: NSTextView) async {
        let desk = Desk(app, box); var r = Seeded(s: UInt64(ProcessInfo.processInfo.environment["SEED"] ?? "") ?? 7)
        let wasOn = app.settings.automatic; app.settings.automatic = true; defer { app.settings.automatic = wasOn }
        let pause = Hafuch.pauseLength + 0.15
        box.isAutomaticQuoteSubstitutionEnabled = false

        desk.clear(.en); await desk.type("שלום מה קורה ", every: 0.02...0.03, &r); await desk.settle()
        check("automatic: fixed while typing", box.string, "שלום מה קורה "); check("automatic: layout switched", desk.layout.rawValue, "he")
        check("automatic: the app knows what is on screen", app.session.strokes.map(\.shown).joined(), box.string)

        desk.clear(.en); await desk.type("בדרך", every: 0.02...0.03, &r); await desk.settle(); check("automatic: waits for a space or a pause", box.string, "csrl")
        await desk.settle(pause); check("automatic: a pause is enough", box.string, "בדרך")

        desk.clear(.en); box.string = "pre"; await desk.type("בדרך ", every: 0.02...0.03, &r); await desk.settle(pause)
        check("automatic: leaves half a word alone", box.string, "precsrl ")

        // Taking a fix back: double-tap, and it stays that way.
        desk.clear(.en); await desk.type("שלום ", every: 0.02...0.03, &r); await desk.settle(); check("automatic: one clear word is enough", box.string, "שלום ")
        await desk.doubleTap(); check("automatic: double-tap takes it back", box.string, "akuo "); check("automatic: and the layout", desk.layout.rawValue, "en")
        await desk.type("מה קורה ", every: 0.02...0.03, &r); await desk.settle(pause); check("automatic: then it keeps out of that text", box.string, "akuo nv eurv ")
        desk.clear(.en); await desk.type("שלום ", every: 0.02...0.03, &r); await desk.settle(pause); check("automatic: and remembers that word", box.string, "akuo ")
        await desk.doubleTap(); check("automatic: which can still be flipped by hand", box.string, "שלום ")
        desk.clear(.en); await desk.type("שלום ", every: 0.02...0.03, &r); await desk.settle(pause); check("automatic: and is then fixed again", box.string, "שלום ")

        desk.clear(.en); await desk.type("תודה ", every: 0.02...0.03, &r); await desk.settle(); let z = CGEvent(keyboardEventSource: nil, virtualKey: 6, keyDown: true)!
        z.flags = .maskCommand; app.handle(.keyDown, z); check("automatic: Command-Z brings the layout back", desk.layout.rawValue, "en")

        desk.clear(.en); await desk.type("בבקשה ", every: 0.02...0.03, &r); await desk.settle(); desk.press(51); desk.press(51); await desk.settle(); await desk.type("ה ועוד ", every: 0.02...0.03, &r); await desk.settle()
        check("automatic: correcting a letter is not taking it back", box.string, "בבקשה ועוד ")

        desk.clear(.en); await desk.type("אנחנו ", every: 0.02...0.03, &r); await desk.settle(); check("automatic: a word that will be erased", box.string, "אנחנו ")
        for _ in 0..<6 { desk.press(51) }; await desk.settle(); await desk.type("how are you ", every: 0.02...0.03, &r); await desk.settle(pause)
        check("automatic: erasing a fixed word is not taking it back", box.string, "how are you ")
        desk.clear(.en); await desk.type("אנחנו ", every: 0.02...0.03, &r); await desk.settle(); check("automatic: nor is the word remembered", box.string, "אנחנו ")
        for _ in 0..<6 { desk.press(51) }; await desk.settle(); desk.layout = .en; await desk.type("אנחנו ", every: 0.02...0.03, &r); await desk.settle(pause)
        check("automatic: until it is typed again the same way", box.string, "tbjbu ")

        // Keys that matter, pressed while the text is being replaced.
        var ends: Set<String> = []; desk.readable = false
        for _ in 0..<10 { desk.clear(.en); await desk.type("מחכים לך ", every: 0.001...0.002, &r); desk.press(36); await desk.settle(0.2); ends.insert(box.string) }
        check("automatic: Return waits for the fix, ten times", ends.sorted().joined(separator: " / "), "מחכים לך \n")
        desk.clear(.en); await desk.type("מחכים לךך", every: 0.02...0.03, &r); desk.press(51); desk.press(49); await desk.settle(pause)
        check("automatic: Backspace keeps its place", box.string, "מחכים לך "); desk.readable = true

        // The box changed the word by itself when the space came.
        desk.clear(.en); desk.onDelivery = { if $0 == "nheucn " { box.string = "Nheucn "; desk.onDelivery = nil } }
        await desk.type("מיקום ", every: 0.02...0.03, &r); await desk.settle(pause); check("automatic: autocorrected word", box.string, "מיקום "); desk.onDelivery = nil

        for (name, place) in [("a list of files", ("test", false)), ("a terminal", ("com.apple.Terminal", true))] as [(String, (String?, Bool))] {
            desk.clear(.en); desk.place = place; await desk.type("מה קורה היום ", every: 0.005...0.01, &r); await desk.settle(pause); check("automatic: not in \(name)", box.string, "nv eurv vhuo ")
            await desk.doubleTap(); check("pressing still works in \(name)", box.string, "מה קורה היום "); desk.place = ("test", true)
        }
        app.settings.automatic = false; desk.clear(.en); await desk.type("מה קורה היום ", every: 0.005...0.01, &r); await desk.settle(pause)
        check("automatic: off means off", box.string, "nv eurv vhuo "); app.settings.automatic = true

        Outside.world.isPassword = { true }
        desk.clear(.en); await desk.type("מה קורה היום ", every: 0.02...0.03, &r); await desk.settle(pause); await desk.doubleTap()
        check("passwords are left alone and not remembered", "\(box.string)\(app.session.isEmpty)", "nv eurv vhuo true"); Outside.world.isPassword = { false }

        // Reaching for the language key just as the fix lands.
        desk.clear(.en); await desk.type("איפה אתם ", every: 0.02...0.03, &r); await desk.settle(); desk.layout = .en; app.layoutChanged(to: .en)
        check("automatic: a late language key does not undo the switch", desk.layout.rawValue, "he")
        try? await Task.sleep(for: .seconds(0.9)); desk.layout = .en; app.layoutChanged(to: .en); check("automatic: later, the language key is theirs", desk.layout.rawValue, "en")

        // Correct text, both languages, must come through untouched.
        for line in ["see you at 8 near the office, bring the docs", "שלחתי לך את הקובץ, תגיד לי מה אתה חושב", "git commit -m \"fix\" && git push", "www.ynet.co.il"] {
            desk.clear(Layouts.isHebrew(line.first!) ? .he : .en); await desk.type(line, every: 0.003...0.008, &r); await desk.settle(pause); check("automatic: leaves correct text alone", box.string, line)
        }
    }

    /// Typing on and on, whatever happens.
    @MainActor static func nonstop(_ app: Hafuch, _ box: NSTextView) async {
        let desk = Desk(app, box); var r = Seeded(s: UInt64(ProcessInfo.processInfo.environment["SEED"] ?? "") ?? 7)
        let wasOn = app.settings.automatic; app.settings.automatic = true; defer { app.settings.automatic = wasOn }
        let pause = Hafuch.pauseLength + 0.15
        box.isAutomaticQuoteSubstitutionEnabled = false

        // Two languages, never switching, in an app that is slow to say what it shows.
        for (late, old) in [(0, false), (0.15, true), (0.4, false)] {
            desk.clear(.en); desk.tellsLate = late; desk.oldLetters = old; var wrong = 0, meant = ""
            for word in "למה it doesn't open on my phone אז ניסיתי שוב מהמחשב and it was really slow ואז פתאום זה חזר but then the tests broke".split(separator: " ") {
                meant += word + " "; await desk.type(word + " ", every: 0.02...0.03, &r); await desk.settle(0.15)
                if box.string != meant { wrong += 1 }
            }
            await desk.settle(pause); check("automatic: two languages, never switching, told \(Int(late * 1000)) ms late", box.string, meant)
            check("automatic: and only \(wrong) of 25 words were ever wrong", String(wrong <= 4), "true")
        }
        desk.tellsLate = 99; desk.oldLetters = false; desk.clear(.en); await desk.type("אנחנו הולכים ", every: 0.02...0.03, &r); await desk.settle(pause)
        check("automatic: an app that shows nothing, like Google Docs", box.string, "אנחנו הולכים "); desk.tellsLate = 0

        // Someone who types without stopping: nothing may be lost, doubled or out of order.
        let lines = ["אמא אני בדרך תשאירי לי אוכל", "what time does the meeting start tomorrow", "תגיד לו שאני מגיע עוד חמש דקות", "please send me the file before lunch",
                     "לא יודע מה קרה לו היום", "Hello Dana, I'll be there in ten minutes", "צריך לעדכן את הגרסה לפני הדמו", "I think we should talk about it later"]
        var fixed = 0; let rounds = Int(ProcessInfo.processInfo.environment["ROUNDS"] ?? "") ?? 24
        for i in 0..<rounds {
            let line = lines[i % lines.count], wrong = Layouts.isHebrew(line.first!) ? Lang.en : .he, fast = Double.random(in: 0.002...0.03, using: &r)
            desk.clear(wrong); desk.lag = [0, 0.005, 0.02, 0.04].randomElement(using: &r)!; desk.readable = Bool.random(using: &r); desk.tellsLate = [0, 0.1, 0.3].randomElement(using: &r)!; desk.oldLetters = Bool.random(using: &r)
            await desk.type(line, every: fast...(fast * 3), &r); await desk.settle()
            if box.string != line { await desk.settle(pause) }
            if box.string != app.session.strokes.map(\.shown).joined() { check("automatic: round \(i), lag \(desk.lag), readable \(desk.readable), told \(desk.tellsLate) late, old letters \(desk.oldLetters), every \(fast)", box.string, app.session.strokes.map(\.shown).joined()) }
            if box.string == line { fixed += 1 }
        }
        check("automatic: fast typing comes out whole", "\(fixed) of \(rounds)", "\(rounds) of \(rounds)")
        desk.lag = 0; desk.readable = true; desk.tellsLate = 0; desk.oldLetters = false
    }

    /// Keys held down. What gets typed was measured on macOS 26, in a text view and a web page: letters and digits once, in both languages, and the rest over and over.
    @MainActor static func heldKeys(_ app: Hafuch, _ desk: Desk) async {
        let box = desk.box, typesHeldOnce = Outside.world.typesHeldOnce; var r = Seeded(s: 7)
        defer { Outside.world.typesHeldOnce = typesHeldOnce; desk.readable = true }
        func typed(_ before: String, _ word: String, held: Int, typed: Bool) async {
            desk.clear(.en); await desk.type(before + word.dropLast(), every: 0.003...0.005, &r); await desk.hold(app.layouts.strokes(from: word).last!.code, repeats: held, typed: typed); await desk.settle()
        }
        for readable in [true, false] {
            desk.readable = readable; app.settings.automatic = false; Outside.world.typesHeldOnce = { _ in true }
            let how = readable ? "" : ", when the box cannot be read"
            await typed("see you ", "שלום", held: 8, typed: false); await desk.doubleTap(); check("held: a letter is typed once\(how)", box.string, "see you שלום")
            desk.clear(.en); await desk.type("12 ", every: 0.003...0.005, &r); await desk.hold(25, repeats: 6, typed: false); await desk.type(" שלום", every: 0.003...0.005, &r); await desk.settle(); await desk.doubleTap(); check("held: so is a digit\(how)", box.string, "12 9 שלום")
            desk.clear(.en); await desk.type("see you", every: 0.003...0.005, &r); await desk.hold(24, repeats: 6, typed: true); await desk.type(" שלום", every: 0.003...0.005, &r); await desk.hold(49, repeats: 3, typed: true); await desk.settle(); await desk.doubleTap()
            check("held: symbols and spaces repeat\(how)", box.string, "see you======= שלום    ")
            desk.clear(.en); await desk.type("see you שלום עולם", every: 0.003...0.005, &r); await desk.hold(51, repeats: 4, typed: true); await desk.settle(); await desk.doubleTap(); check("held: so does Backspace\(how)", box.string, "see you שלום")
            Outside.world.typesHeldOnce = { _ in false }; await typed("see you ", "שלום", held: 3, typed: true); await desk.doubleTap(); check("held: with that switched off, letters do too\(how)", box.string, "see you שלוםםםם")
            // Terminals do as they like, whatever the user chose.
            Outside.world.typesHeldOnce = { _ in true }; await typed("see you ", "שלום", held: 8, typed: true); await desk.doubleTap(); check("held: nothing before the word is lost, if an app repeats after all\(how)", String(box.string.hasPrefix("see you ")), "true")
            app.settings.automatic = true
            await typed("see you ", "עכשיו", held: 8, typed: false); await desk.settle(Hafuch.pauseLength + 0.15); check("held: fixed after a pause\(how)", box.string, "see you עכשיו")
        }
    }
}
