import AppKit
import Carbon

/// Everything the app does to the outside world or learns from it, replaceable so tests never touch the real one.
struct Outside: @unchecked Sendable {
    var post: (CGEvent) -> Void = { $0.post(tap: .cgSessionEventTap); usleep(700) }
    var select: (TISInputSource) -> Void = { TISSelectInputSource($0) }
    /// macOS lists us by itself the first time we start, so this only has to show the list. Its own question adds a second window that is easily lost behind others.
    var askForAccess: () -> Void = { NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!) }
    var field: (_ timeout: Float) -> Field? = { Field.focused(timeout: $0) }
    var destination: () -> (app: String?, isText: Bool) = { Field.destination(timeout: 0.05) }
    var frontApp: @MainActor () -> NSRunningApplication? = { NSWorkspace.shared.frontmostApplication }
    var language: () -> Lang = { Layouts.currentLang() }
    /// Whether macOS keeps the repeats of a held letter from this app, as it does unless the user switched that off, for all apps or for one.
    var typesHeldOnce: (_ app: String?) -> Bool = { app in
        var isSet = DarwinBoolean(false)
        let on = CFPreferencesGetAppBooleanValue("ApplePressAndHoldEnabled" as CFString, app as CFString? ?? kCFPreferencesCurrentApplication, &isSet)
        return on || !isSet.boolValue
    }
    /// A password box has the keyboard, in any app.
    var isPassword: () -> Bool = { IsSecureEventInputEnabled() }
    /// Sticky Keys is for pressing Shift, Command and the like and then another key, rather than both at once. Tapping them then holds them down.
    var stickyKeys: () -> Bool = {
        let domain = "com.apple.universalaccess" as CFString
        CFPreferencesAppSynchronize(domain)
        return CFPreferencesGetAppBooleanValue("stickyKey" as CFString, domain, nil)
    }
    /// Takes these keys from every app and reports them to `HotKey.pressed`. With nil, leaves them all alone.
    var hotKey: @MainActor (Combination?) -> Void = { HotKey.set($0) }
    /// macOS may refuse to make a menu-bar app the active one, which would leave the window behind everything else.
    var show: @MainActor (NSWindow) -> Void = { $0.makeKeyAndOrderFront(nil); $0.orderFrontRegardless(); NSApp.activate(ignoringOtherApps: true) }
    nonisolated(unsafe) static var world = Outside()
}

/// Types into whatever has focus, the same way a keyboard would, so it works in any app.
enum Keyboard {
    /// Stamped on our own events so we do not mistake them for the user's.
    static let mark: Int64 = 0x4841_4655
    /// Stamped on keys of the user's that we held back and are now passing on.
    static let replayed: Int64 = 0x4841_4656
    private static let queue = DispatchQueue(label: "hafuch.typing", qos: .userInteractive)
    private static let source = CGEventSource(stateID: .privateState)

    static func events(deleting count: Int, inserting text: String) -> [CGEvent] {
        var out: [CGEvent] = []
        // Some text boxes ignore a synthetic backspace unless it spells out the delete character.
        for _ in 0..<max(0, count) { out += press(51, text: "\u{7f}") }
        // One event carries at most 20 UTF-16 units; never split a character across two.
        var chunk = ""
        for c in text {
            if chunk.utf16.count + c.utf16.count > 20 { out += press(0, text: chunk); chunk = "" }
            chunk.append(c)
        }
        if !chunk.isEmpty { out += press(0, text: chunk) }
        return out
    }

    static func replace(deleting count: Int, inserting text: String) async { await send(events(deleting: count, inserting: text)) }

    static func shortcut(_ code: UInt16, _ flags: CGEventFlags) async { await send(press(code, flags: flags)) }

    /// Returns once everything is on its way, in order.
    static func send(_ events: [CGEvent]) async {
        nonisolated(unsafe) let events = events
        await withCheckedContinuation { done in
            queue.async {
                for e in events { Outside.world.post(e) }
                done.resume()
            }
        }
    }

    private static func press(_ code: UInt16, text: String? = nil, flags: CGEventFlags = []) -> [CGEvent] {
        [true, false].compactMap { down in
            guard let e = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: down) else { return nil }
            e.flags = flags
            e.setIntegerValueField(.eventSourceUserData, value: mark)
            if let text { let units = Array(text.utf16); e.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units) }
            return e
        }
    }
}

/// The keys the user picked as the shortcut. macOS tells us about them instead of the app in front, once however long they are held, and asks for no permission.
@MainActor enum HotKey {
    static var pressed: () -> Void = {}
    private static var current: EventHotKeyRef?, handler: EventHandlerRef?

    static func set(_ keys: Combination?) {
        if let current { UnregisterEventHotKey(current) }
        current = nil
        guard let keys else { return }
        if handler == nil {
            var kind = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
            InstallEventHandler(GetEventDispatcherTarget(), { _, _, _ in MainActor.assumeIsolated { HotKey.pressed() }; return noErr }, 1, &kind, nil, &handler)
        }
        RegisterEventHotKey(UInt32(keys.code), UInt32(keys.modifiers), EventHotKeyID(signature: 0x4841_4655, id: 1), GetEventDispatcherTarget(), 0, &current)
    }
}

/// Holds back the keys pressed during a rewrite, so that they cannot land in the middle of it.
final class KeyHold: @unchecked Sendable {
    private let lock = NSLock()
    private var kept: [CGEvent] = [], since: Date?
    private var tap: CFMachPort?

    /// Creates the tap switched off: it is in the keyboard's path only for the moment of a rewrite.
    func makeTap() -> CFMachPort? {
        let callback: CGEventTapCallBack = { _, type, event, me in
            let hold = Unmanaged<KeyHold>.fromOpaque(me!).takeUnretainedValue()
            return (type == .keyDown || type == .keyUp) && hold.keep(event) ? nil : Unmanaged.passUnretained(event)
        }
        tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap,
                                eventsOfInterest: 1 << CGEventType.keyDown.rawValue | 1 << CGEventType.keyUp.rawValue,
                                callback: callback, userInfo: Unmanaged.passUnretained(self).toOpaque())
        if let tap { CGEvent.tapEnable(tap: tap, enable: false) }
        return tap
    }

    func invalidate() {
        if let tap { CFMachPortInvalidate(tap) }
        tap = nil
    }

    var isHolding: Bool { lock.withLock { since != nil } }

    /// True when the key was taken. Never for longer than a second, whatever goes wrong.
    func keep(_ event: CGEvent) -> Bool {
        lock.withLock {
            guard let since, Date().timeIntervalSince(since) < 1, ![Keyboard.mark, Keyboard.replayed].contains(event.getIntegerValueField(.eventSourceUserData)),
                  let copy = event.copy() else { return false }
            kept.append(copy)
            return true
        }
    }

    func begin() {
        lock.withLock { since = Date() }
        if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
    }

    /// Passes the held keys on, as they come out on the layout now in use, and lets go.
    func end(typing text: (CGEvent) -> String?) async {
        while true {
            let batch = lock.withLock { let all = kept; kept = []; if all.isEmpty { since = nil }; return all }
            if batch.isEmpty { break }
            for e in batch {
                e.setIntegerValueField(.eventSourceUserData, value: Keyboard.replayed)
                if let units = text(e).map({ Array($0.utf16) }) { e.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units) }
            }
            await Keyboard.send(batch)
        }
        if let tap { CGEvent.tapEnable(tap: tap, enable: false) }
    }
}

/// Borrowing the clipboard, for apps that do not expose their selection. Always put back afterwards.
@MainActor enum Clipboard {
    static func copySelection() async -> String? {
        let board = NSPasteboard.general, before = board.changeCount, saved = snapshot()
        await Keyboard.shortcut(8, .maskCommand)
        for _ in 0..<25 where board.changeCount == before { try? await Task.sleep(for: .milliseconds(10)) }
        guard board.changeCount != before else { return nil }
        let text = board.string(forType: .string)
        restore(saved)
        // Code editors copy the whole line when nothing is selected; that is not a selection.
        guard let text, !text.isEmpty, !text.hasSuffix("\n") else { return nil }
        return text
    }

    /// Returns once the paste is on its way; the old clipboard comes back a moment later.
    static func paste(_ text: String) async {
        let board = NSPasteboard.general, saved = snapshot()
        board.clearContents()
        board.setString(text, forType: .string)
        board.setString("", forType: .init("org.nspasteboard.TransientType"))
        let ours = board.changeCount
        await Keyboard.shortcut(9, .maskCommand)
        Task {
            try? await Task.sleep(for: .milliseconds(300))
            if board.changeCount == ours { restore(saved) }
        }
    }

    private static func snapshot() -> [NSPasteboardItem] {
        (NSPasteboard.general.pasteboardItems ?? []).map { item in
            let copy = NSPasteboardItem()
            for type in item.types { if let data = item.data(forType: type) { copy.setData(data, forType: type) } }
            return copy
        }
    }

    private static func restore(_ items: [NSPasteboardItem]) {
        NSPasteboard.general.clearContents()
        if !items.isEmpty { NSPasteboard.general.writeObjects(items) }
    }
}
