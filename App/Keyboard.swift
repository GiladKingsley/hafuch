import AppKit
import Carbon

/// The app's only effects on the outside world, replaceable so tests never touch the real keyboard.
struct Outside: @unchecked Sendable {
    var post: (CGEvent) -> Void = { $0.post(tap: .cgSessionEventTap); usleep(700) }
    var select: (TISInputSource) -> Void = { TISSelectInputSource($0) }
    var askForAccess: () -> Void = { AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary) }
    nonisolated(unsafe) static var world = Outside()
}

/// Types into whatever has focus, the same way a keyboard would, so it works in any app.
enum Keyboard {
    /// Stamped on our own events so we do not mistake them for the user's.
    static let mark: Int64 = 0x4841_4655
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

    static func replace(deleting count: Int, inserting text: String) {
        let events = Self.events(deleting: count, inserting: text)
        queue.async { send(events) }
    }

    static func shortcut(_ code: UInt16, _ flags: CGEventFlags) {
        let events = press(code, flags: flags)
        queue.async { send(events) }
    }

    private static func send(_ events: [CGEvent]) {
        for e in events { Outside.world.post(e) }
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

/// Borrowing the clipboard, for apps that do not expose their selection. Always put back afterwards.
@MainActor enum Clipboard {
    static func copySelection() async -> String? {
        let board = NSPasteboard.general, before = board.changeCount, saved = snapshot()
        Keyboard.shortcut(8, .maskCommand)
        for _ in 0..<25 where board.changeCount == before { try? await Task.sleep(for: .milliseconds(10)) }
        guard board.changeCount != before else { return nil }
        let text = board.string(forType: .string)
        restore(saved)
        // Code editors copy the whole line when nothing is selected; that is not a selection.
        guard let text, !text.isEmpty, !text.hasSuffix("\n") else { return nil }
        return text
    }

    static func paste(_ text: String) async {
        let board = NSPasteboard.general, saved = snapshot()
        board.clearContents()
        board.setString(text, forType: .string)
        board.setString("", forType: .init("org.nspasteboard.TransientType"))
        let ours = board.changeCount
        Keyboard.shortcut(9, .maskCommand)
        try? await Task.sleep(for: .milliseconds(300))
        if board.changeCount == ours { restore(saved) }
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
