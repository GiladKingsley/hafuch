import AppKit
import Carbon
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
        DispatchQueue.main.asyncAfter(deadline: .now() + 45) { print("timed out"); exit(2) }
        ns.run()
    }

    @MainActor static func run() async {
        nonisolated(unsafe) var sent: [CGEvent] = []
        var layout = "none"
        Outside.world = Outside(post: { sent.append($0) }, select: { s in
            layout = Unmanaged<AnyObject>.fromOpaque(TISGetInputSourceProperty(s, kTISPropertyInputSourceID)).takeUnretainedValue() as! String
        }, askForAccess: {})

        let app = Hafuch()
        app.applicationDidFinishLaunching(Notification(name: .init("test")))
        let menu = NSMenu(); app.menuNeedsUpdate(menu)
        check("menu builds", menu.items.map(\.title).filter { !$0.isEmpty }.joined(separator: " | "),
              "Allow Accessibility access… | Flip what I just typed | Double-tap ⇧ Shift | Tap right ⌘ Command | Tap right ⌥ Option | Open at Login | Quit Hafuch")
        let L = app.layouts!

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
            try? await Task.sleep(for: .milliseconds(60))
        }
        /// Presses the keys for `meant` while `on` is active; both the box and the app see them.
        func type(_ meant: String, on: Lang, into box: NSResponder) {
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

        if IsSecureEventInputEnabled() { print("note: another app has secure input on; results below will fail") }
        window.makeFirstResponder(text)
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
        app.handle(.keyDown, real); let lang = Layouts.currentLang()
        check("reads the live layout (\(lang))", app.session.strokes.first?.shown ?? "nil", lang == .en ? "a" : "ש")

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
    }
}
