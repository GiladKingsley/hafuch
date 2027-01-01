import AppKit
import Carbon
import ServiceManagement

@MainActor final class Hafuch: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private(set) var layouts: Layouts!, session: Session!
    private var taps = TapDetector(trigger: Trigger(rawValue: UserDefaults.standard.string(forKey: "trigger") ?? "") ?? .doubleShift)
    private var status: NSStatusItem!
    private var tap: CFMachPort?
    private var busy = false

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

        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.session.reset() }
        }
        Outside.world.askForAccess()
        start()
    }

    /// Waits for the Accessibility permission, then starts listening.
    private func start() {
        status.button?.appearsDisabled = tap == nil
        guard tap == nil else { return }
        if AXIsProcessTrusted(), listen() { status.button?.appearsDisabled = false; return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in self?.start() }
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
        nonisolated(unsafe) let port = tap
        let thread = Thread {
            CFRunLoopAddSource(CFRunLoopGetCurrent(), CFMachPortCreateRunLoopSource(nil, port, 0), .commonModes)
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
            guard let own = Self.modifiers[code] else { return taps.interrupt() }
            let others = flags.intersection([.maskShift, .maskCommand, .maskAlternate, .maskControl]).subtracting(own)
            if taps.modifier(code, down: flags.contains(own), othersHeld: !others.isEmpty, at: Double(event.timestamp) / 1e9) { fix() }
        case .keyDown:
            taps.interrupt()
            if IsSecureEventInputEnabled() { return session.reset() }
            key(code, flags, event)
        default:  // A click may have moved the caret.
            taps.interrupt()
            session.reset()
        }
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
        case _ where command || control: return session.reset()
        case kVK_Delete: return option ? session.deleteWord() : session.backspace()
        case kVK_Return, kVK_ANSI_KeypadEnter, kVK_Tab, kVK_LeftArrow, kVK_RightArrow, kVK_UpArrow, kVK_DownArrow,
             kVK_Home, kVK_End, kVK_PageUp, kVK_PageDown: return session.reset()
        default: break
        }
        var length = 0, units = [UniChar](repeating: 0, count: 8)
        event.keyboardGetUnicodeString(maxStringLength: units.count, actualStringLength: &length, unicodeString: &units)
        let shown = String(utf16CodeUnits: units, count: length)
        if let first = shown.unicodeScalars.first, (0xF700...0xF8FF).contains(first.value) || first.value < 32 { return }
        session.type(code: code, shift: flags.contains(.maskShift), caps: flags.contains(.maskAlphaShift), shown: shown, current: Layouts.currentLang())
    }

    // MARK: Fixing

    @objc private func fix() {
        guard !busy, !IsSecureEventInputEnabled() else { return NSSound.beep() }
        busy = true
        Task {
            await apply()
            busy = false
        }
    }

    private func apply() async {
        let field = Field.focused()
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
        guard let edit else { return NSSound.beep() }

        let count = overSelection ? 0 : deletionCount(typed: edit.delete, onScreen: field?.beforeCaret) + extra
        if edit.insert.contains(where: \.isNewline) || edit.insert.utf16.count > 400 {
            // Typing a line break could send a chat message; pasting one does not.
            Keyboard.replace(deleting: count, inserting: "")
            await Clipboard.paste(edit.insert)
        } else {
            Keyboard.replace(deleting: count, inserting: edit.insert)
        }
        Outside.world.select(layouts.source(edit.lang))
    }

    // MARK: Menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func add(_ title: String, _ action: Selector?, on: Bool = false, key: String = "") -> NSMenuItem {
            let item = menu.addItem(withTitle: title, action: action, keyEquivalent: key)
            item.target = self
            item.state = on ? .on : .off
            return item
        }
        if tap == nil {
            _ = add("Allow Accessibility access…", #selector(openPermissions))
            menu.addItem(.separator())
        }
        menu.addItem(.sectionHeader(title: "Flip what I just typed"))
        for trigger in Trigger.allCases {
            add(trigger.title, #selector(choose), on: taps.trigger == trigger).representedObject = trigger.rawValue
        }
        menu.addItem(.separator())
        _ = add("Open at Login", #selector(toggleLogin), on: SMAppService.mainApp.status == .enabled)
        menu.addItem(withTitle: "Quit Hafuch", action: #selector(NSApplication.terminate), keyEquivalent: "q")
    }

    @objc private func choose(_ item: NSMenuItem) {
        guard let raw = item.representedObject as? String, let trigger = Trigger(rawValue: raw) else { return }
        taps.trigger = trigger
        UserDefaults.standard.set(raw, forKey: "trigger")
    }

    @objc private func toggleLogin() {
        do {
            if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() } else { try SMAppService.mainApp.register() }
        } catch { NSAlert(error: error).runModal() }
    }

    @objc private func openPermissions() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
    }
}
