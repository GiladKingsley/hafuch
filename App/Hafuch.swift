import AppKit
import Carbon
import SwiftUI

@MainActor final class Hafuch: NSObject, NSApplicationDelegate, NSMenuDelegate, NSWindowDelegate {
    private(set) var layouts: Layouts!, session: Session!
    let settings = Settings(), hold = KeyHold()
    private var taps = TapDetector(trigger: .doubleShift)
    private var status: NSStatusItem!
    private var tap: CFMachPort?, tapLoop: CFRunLoop?
    private(set) var busy = false, appSwitches: NSObjectProtocol?
    private var pause: DispatchWorkItem?
    /// A space went by while a fix was under way.
    private var missedSpace = false
    /// The layout an automatic fix switched to, and when.
    private var switched: (to: Lang, at: Date)?
    private(set) var window: NSWindow?
    /// The last key pressed, if that was for the user's own shortcut.
    private var taken: UInt16?
    /// Sees the keys and clicks in our own window while the user picks a shortcut.
    private var picker: Any?

    func applicationDidFinishLaunching(_: Notification) {
        guard let layouts = Layouts(), let url = Bundle.main.url(forResource: "model", withExtension: "bin"), let model = try? Model(contentsOf: url) else {
            let alert = NSAlert()
            alert.messageText = "Hafuch needs an English and a Hebrew keyboard layout"
            alert.informativeText = "Add both in System Settings › Keyboard › Input Sources, then open Hafuch again."
            alert.runModal()
            return NSApp.terminate(nil)
        }
        self.layouts = layouts
        session = Session(layouts: layouts, model: model)

        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        status.button?.image = NSImage(systemSymbolName: "cup.and.saucer.fill", accessibilityDescription: "Hafuch")
        status.menu = NSMenu()
        status.menu!.delegate = self

        appSwitches = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.forget() }
        }
        DistributedNotificationCenter.default().addObserver(forName: .init(kTISNotifySelectedKeyboardInputSourceChanged as String), object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.layoutChanged(to: Layouts.currentLang()) }
        }
        // Access can also be taken away while we run.
        DistributedNotificationCenter.default().addObserver(forName: .init("com.apple.accessibility.api"), object: nil, queue: .main) { [weak self] _ in
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { MainActor.assumeIsolated { self?.checkAccess() } }
        }
        NSApp.mainMenu = Self.shortcuts()
        HotKey.pressed = { [weak self] in self?.shortcutPressed() }
        settings.shortcutChanged = { [weak self] in self?.listenForShortcut() }
        start()
        if !settings.allowed { showSettings() }
    }

    /// Waits for the Accessibility permission, then starts listening.
    private func start() {
        let allowed = AXIsProcessTrusted() && listen()
        status.button?.appearsDisabled = !allowed
        if settings.allowed != allowed { settings.allowed = allowed }
        if !allowed { DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in self?.start() } }
    }

    /// Lets go of the keyboard once we may no longer use it, and goes back to waiting.
    private func checkAccess() {
        guard let tap, !AXIsProcessTrusted() else { return }
        CFMachPortInvalidate(tap)
        hold.invalidate()
        if let tapLoop { CFRunLoopStop(tapLoop) }
        (self.tap, tapLoop) = (nil, nil)
        forget()
        start()
    }

    // MARK: Listening

    private func listen() -> Bool {
        let kinds: [CGEventType] = [.keyDown, .flagsChanged, .leftMouseDown, .rightMouseDown, .otherMouseDown]
        let mask = kinds.reduce(CGEventMask(0)) { $0 | 1 << $1.rawValue }
        // Runs on its own thread and only forwards, so typing does not wait on the work we do.
        let callback: CGEventTapCallBack = { _, type, event, me in
            let app = Unmanaged<Hafuch>.fromOpaque(me!).takeUnretainedValue()
            if event.getIntegerValueField(.eventSourceUserData) != Keyboard.mark, let copy = event.copy() {
                nonisolated(unsafe) let copy = copy
                DispatchQueue.main.async { MainActor.assumeIsolated { app.handle(type, copy) } }
            }
            return Unmanaged.passUnretained(event)
        }
        // Listen-only keeps us out of the keyboard's path altogether. Where macOS wants a separate permission
        // for that, the ordinary kind works with the Accessibility access we already have.
        let options: CGEventTapOptions = CGPreflightListenEventAccess() ? .listenOnly : .defaultTap
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: options, eventsOfInterest: mask,
                                          callback: callback, userInfo: Unmanaged.passUnretained(self).toOpaque()) else { return false }
        self.tap = tap
        nonisolated(unsafe) let ports = [tap, hold.makeTap()].compactMap { $0 }
        let thread = Thread { [weak self] in
            nonisolated(unsafe) let loop = CFRunLoopGetCurrent()!
            for port in ports { CFRunLoopAddSource(loop, CFMachPortCreateRunLoopSource(nil, port, 0), .commonModes) }
            DispatchQueue.main.async { MainActor.assumeIsolated { self?.tapLoop = loop } }
            CFRunLoopRun()
        }
        thread.qualityOfService = .userInteractive
        thread.start()
        return true
    }

    func handle(_ type: CGEventType, _ event: CGEvent) {
        let code = UInt16(event.getIntegerValueField(.keyboardEventKeycode)), flags = event.flags
        switch type {
        case .tapDisabledByTimeout, .tapDisabledByUserInput:
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
        case .flagsChanged:
            pause?.cancel()
            if taps.trigger != settings.trigger { taps.trigger = settings.trigger }
            guard let own = Self.modifiers[code] else { return taps.interrupt() }
            let others = flags.intersection([.maskShift, .maskCommand, .maskAlternate, .maskControl]).subtracting(own)
            if taps.modifier(code, down: flags.contains(own), othersHeld: !others.isEmpty, at: Double(event.timestamp) / 1e9),
               !settings.picking, !Outside.world.stickyKeys() { fix() }
        case .keyDown:
            taps.interrupt()
            pause?.cancel()
            if Outside.world.isPassword() { return forget() }
            // The user's own shortcut passes here too, but it is `shortcutPressed` that acts on it. Nothing else gets to see that key
            // until it is let go, even if it goes on repeating after Command and the like are. Nor what is pressed while picking another.
            if event.getIntegerValueField(.keyboardEventAutorepeat) == 0 { taken = settings.trigger.own == Combination(code: code, flags: flags) ? code : nil }
            if code == taken || settings.picking { return }
            key(code, flags, event)
        default:  // A click may have moved the caret.
            taps.interrupt()
            forget()
        }
    }

    /// The caret may be anywhere now, so nothing we remember can be relied on.
    private func forget() {
        pause?.cancel()
        session.reset()
    }

    private static let modifiers: [UInt16: CGEventFlags] = [56: .maskShift, 60: .maskShift, 54: .maskCommand, 55: .maskCommand,
                                                            58: .maskAlternate, 61: .maskAlternate, 59: .maskControl, 62: .maskControl]

    private func key(_ code: UInt16, _ flags: CGEventFlags, _ event: CGEvent) {
        let command = flags.contains(.maskCommand), control = flags.contains(.maskControl), option = flags.contains(.maskAlternate)
        switch Int(code) {
        case kVK_Space where control: return  // Switching layout.
        case kVK_ANSI_C where command: return
        case kVK_F18, kVK_F19: return  // RTL Switch sends these to change text direction; the caret stays put.
        case kVK_Escape, kVK_ForwardDelete: return
        case kVK_ANSI_Z where command:
            // Undoing our fix brings the old text back, so bring the layout back too.
            if let lang = session.declineFix() { switched = nil; Outside.world.select(layouts.source(lang)) }
            return session.reset()
        case _ where command || control: return session.reset()
        case kVK_Delete: return option ? session.deleteWord() : session.backspace()
        case kVK_Return, kVK_ANSI_KeypadEnter, kVK_Tab, kVK_LeftArrow, kVK_RightArrow, kVK_UpArrow, kVK_DownArrow,
             kVK_Home, kVK_End, kVK_PageUp, kVK_PageDown: return session.reset()
        default: break
        }
        var length = 0, units = [UniChar](repeating: 0, count: 8)
        event.keyboardGetUnicodeString(maxStringLength: units.count, actualStringLength: &length, unicodeString: &units)
        var shown = String(utf16CodeUnits: units, count: length)
        let shift = flags.contains(.maskShift), caps = flags.contains(.maskAlphaShift), current = Outside.world.language()
        // After the layout changes, the letters on a key can go on coming from the old one, for as long as the user keeps typing.
        // What appears in the text box follows the change at once, so the layout has the last word.
        if event.getIntegerValueField(.eventSourceUserData) != Keyboard.replayed, shown == layouts.typed(code, shift: shift, caps: caps, on: current.other) {
            shown = layouts.typed(code, shift: shift, caps: caps, on: current)
        }
        if let first = shown.unicodeScalars.first, (0xF700...0xF8FF).contains(first.value) || first.value < 32 { return }
        // Holding a letter or a digit types it once, as macOS would rather offer its accents. Everything else repeats.
        let isKept = event.getIntegerValueField(.keyboardEventAutorepeat) != 0 && shown.allSatisfy { $0.isLetter || $0.isNumber }
            && Outside.world.typesHeldOnce(Outside.world.frontApp()?.bundleIdentifier)
        if !isKept { session.type(code: code, shift: shift, caps: caps, shown: shown, current: current) }
        watch(afterSpace: code == UInt16(kVK_Space))
    }

    // MARK: The user's own shortcut

    /// Not while a new one is being picked, so that the same keys can be picked again.
    private func listenForShortcut() {
        Outside.world.hotKey(settings.allowed && !settings.picking ? settings.trigger.own : nil)
        if settings.picking, picker == nil {
            picker = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseDown, .rightMouseDown, .otherMouseDown]) { [weak self] event in
                nonisolated(unsafe) let event = event
                return MainActor.assumeIsolated { self?.pick(event) ?? true } ? event : nil
            }
        } else if !settings.picking, let picker {
            NSEvent.removeMonitor(picker)
            self.picker = nil
        }
    }

    /// Takes the next keys that will do, until the user changes their mind. True when the event is not for us.
    func pick(_ event: NSEvent) -> Bool {
        guard event.type == .keyDown else { settings.picking = false; return true }
        let keys = Combination(code: event.keyCode, flags: CGEventFlags(rawValue: UInt64(event.modifierFlags.rawValue)))
        if keys.isUsable { settings.trigger = .own(keys) }
        if keys.isUsable || Int(event.keyCode) == kVK_Escape { settings.picking = false }
        return false
    }

    func shortcutPressed() {
        taps.interrupt()
        pause?.cancel()
        fix(hurried: true)
    }

    // MARK: Fixing when asked

    /// `hurried`: macOS brings us a hot key by another way than the letters before it, which may still be on theirs.
    private func fix(hurried: Bool = false) {
        guard !busy, !Outside.world.isPassword() else { return NSSound.beep() }
        busy = true
        switched = nil
        Task {
            hold.begin()
            if hurried { await caughtUp() }
            let lang = await apply()
            await letGo(lang)
            busy = false
        }
    }

    /// Returns the layout to go on in, or nil when there was nothing to fix.
    private func apply() async -> Lang? {
        let field = Outside.world.field(0.25)
        var edit: Edit?, extra = 0, overSelection = false
        if !session.isEmpty {
            edit = session.press()
            // Selecting text clears the session, so a selection here is an inline suggestion (address bars).
            // The first backspace only dismisses it.
            if let field, !field.selection.isEmpty { extra = 1 }
        } else if let field, !field.selection.isEmpty {
            edit = session.press(selection: field.selection)
            overSelection = true
        } else if let line = field?.line, line.contains(where: { !$0.isWhitespace }) {
            session.load(textBeforeCaret: line)
            edit = session.press()
        } else if field?.beforeCaret == nil, let text = await Clipboard.copySelection() {
            edit = session.press(selection: text)
            overSelection = true
        }
        guard let edit else { NSSound.beep(); return nil }

        let count = overSelection ? 0 : deletionCount(typed: edit.delete, onScreen: field?.beforeCaret) + extra
        if edit.insert.contains(where: \.isNewline) || edit.insert.utf16.count > 400 {
            // Typing a line break could send a chat message; pasting one does not.
            await Keyboard.replace(deleting: count, inserting: "")
            await Clipboard.paste(edit.insert)
        } else {
            await Keyboard.replace(deleting: count, inserting: edit.insert)
        }
        Outside.world.select(layouts.source(edit.lang))
        return edit.lang
    }

    /// Passes on what was typed meanwhile, in the language now in use.
    private func letGo(_ lang: Lang?) async {
        await hold.end { [layouts] event in
            guard let lang, event.flags.isDisjoint(with: [.maskCommand, .maskControl, .maskAlternate]) else { return nil }
            let text = layouts!.typed(UInt16(event.getIntegerValueField(.keyboardEventKeycode)), shift: event.flags.contains(.maskShift),
                                      caps: event.flags.contains(.maskAlphaShift), on: lang)
            return text.isEmpty ? nil : text
        }
    }

    // MARK: Fixing as the user types

    /// How long without a key counts as having stopped.
    static let pauseLength = 0.6

    private func watch(afterSpace: Bool) {
        if busy, afterSpace { missedSpace = true }
        guard settings.automatic, !busy, !settings.isQuiet(Outside.world.frontApp()?.bundleIdentifier) else { return }
        if afterSpace { fixUnasked(paused: false) }
        let item = DispatchWorkItem { [weak self] in MainActor.assumeIsolated { self?.fixUnasked(paused: true) } }
        pause = item
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.pauseLength, execute: item)
    }

    private func fixUnasked(paused: Bool) {
        guard !busy, !Outside.world.isPassword(), let first = session.automaticFix(paused: paused) else { return }
        busy = true
        pause?.cancel()
        Task {
            hold.begin()
            await caughtUp()
            var lang: Lang?
            // Keys may have got in just before the hold, and the user may have clicked elsewhere while we looked.
            if let fix = session.automaticFix(paused: paused), !paused || fix.edit == first.edit, let count = await deletions(for: fix),
               session.automaticFix(paused: paused)?.edit == fix.edit {
                session.accept(fix)
                await Keyboard.replace(deleting: count, inserting: fix.edit.insert)
                Outside.world.select(layouts.source(fix.edit.lang))
                lang = fix.edit.lang
                switched = (fix.edit.lang, Date())
            }
            await letGo(lang)
            busy = false
            if missedSpace { missedSpace = false; watch(afterSpace: true) }
        }
    }

    /// Someone who notices the mistake reaches for the language key. If we got there first, that key would take them
    /// back to the wrong layout, so right after a fix we stay where the fix left us.
    func layoutChanged(to lang: Lang) {
        guard let last = switched, lang != last.to, Date().timeIntervalSince(last.at) < 0.8 else { return }
        switched = nil
        Outside.world.select(layouts.source(last.to))
    }

    /// How many backspaces an automatic fix needs, or nil when this is no place for one.
    /// Unasked, so unlike a press it does nothing if the screen shows something other than what was typed.
    private func deletions(for fix: Session.Proposal) async -> Int? {
        let typed = fix.edit.delete, place = Outside.world.destination()
        guard place.isText, !settings.isQuiet(place.app) else { return nil }
        var screen = "", extra = 0
        let justFixed = switched.map { Date().timeIntervalSince($0.at) < 1 } ?? false
        // The key that set us off may not have reached the text box yet.
        for _ in 0..<10 {
            // Some show nothing at all, like the hidden box Google Docs types into.
            guard let field = Outside.world.field(0.05), let text = field.beforeCaret, text.contains(where: { !$0.isWhitespace && $0 != "\u{200b}" }) else { return deletionCount(typed: typed, onScreen: nil) }
            screen = text.replacingOccurrences(of: "\u{a0}", with: " ")
            extra = field.selection.isEmpty ? 0 : 1
            if screen.hasSuffix(typed) { break }
            try? await Task.sleep(for: .milliseconds(8))
        }
        // Typed into the middle of a word: we only know part of it.
        if fix.before.isEmpty, screen.hasSuffix(typed), let before = screen.dropLast(typed.count).last, before.isLetter { return nil }
        return foundCount(typed: typed, onScreen: screen, after: fix.before, replaced: justFixed ? fix.replaced : "").map { $0 + extra }
    }

    /// Waits until every key that got past the hold has been handled.
    private func caughtUp() async {
        // One may still be between macOS and the listener, where nothing can be seen of it.
        try? await Task.sleep(for: .milliseconds(5))
        await withCheckedContinuation { done in
            guard let tapLoop else { return DispatchQueue.main.async { done.resume() } }
            CFRunLoopPerformBlock(tapLoop, CFRunLoopMode.commonModes.rawValue) { DispatchQueue.main.async { done.resume() } }
            CFRunLoopWakeUp(tapLoop)
        }
    }

    // MARK: Menu and settings

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func add(_ title: String, _ action: Selector, on: Bool = false, key: String = "") {
            let item = menu.addItem(withTitle: title, action: action, keyEquivalent: key)
            item.target = self
            item.state = on ? .on : .off
        }
        if !settings.allowed {
            add("Allow Accessibility Access…", #selector(allow))
            menu.addItem(.separator())
        }
        add("Fix as I Type", #selector(toggleAutomatic), on: settings.automatic)
        if settings.automatic, let app = Outside.world.frontApp(), app != .current, let name = app.localizedName {
            add("Except in \(name)", #selector(toggleQuiet), on: settings.isQuiet(app.bundleIdentifier))
        }
        menu.addItem(.separator())
        add("Settings…", #selector(showSettings), key: ",")
        menu.addItem(withTitle: "Quit Hafuch", action: #selector(NSApplication.terminate), keyEquivalent: "q")
    }

    @objc private func toggleAutomatic() { settings.automatic.toggle() }

    @objc private func toggleQuiet() {
        guard let app = Outside.world.frontApp()?.bundleIdentifier else { return }
        settings.setQuiet(app, !settings.isQuiet(app))
    }

    @objc private func allow() { Outside.world.askForAccess() }

    @objc func showSettings() {
        if window == nil {
            let window = NSWindow(contentViewController: NSHostingController(rootView: SettingsView(settings: settings) { [weak self] in self?.allow() }))
            window.title = "Hafuch"
            window.styleMask = [.titled, .closable]
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]  // Wherever the user is, over a full-screen app too.
            window.setContentSize(window.contentViewController!.view.fittingSize)
            window.center()
            self.window = window
        }
        Outside.world.show(window!)
    }

    func windowDidBecomeKey(_: Notification) { settings.stickyKeys = Outside.world.stickyKeys() }

    func windowDidResignKey(_: Notification) { settings.picking = false }

    func windowWillClose(_: Notification) { settings.picking = false; window = nil }

    /// Opening the app again is a way in when the menu bar is too full to show the icon.
    func applicationShouldHandleReopen(_: NSApplication, hasVisibleWindows _: Bool) -> Bool { showSettings(); return false }

    /// Never seen, as we have no menu bar of our own, but without it ⌘C, ⌘V, ⌘Z and ⌘W do nothing in the window.
    private static func shortcuts() -> NSMenu {
        let all = NSMenu(), menu = NSMenu()
        all.addItem(withTitle: "", action: nil, keyEquivalent: "").submenu = menu
        for (action, key) in [("undo:", "z"), ("redo:", "Z"), ("cut:", "x"), ("copy:", "c"), ("paste:", "v"), ("selectAll:", "a"), ("performClose:", "w"), ("terminate:", "q")] {
            menu.addItem(withTitle: action, action: Selector(action), keyEquivalent: key)
        }
        return all
    }
}
