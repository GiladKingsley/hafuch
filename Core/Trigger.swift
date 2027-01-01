import Carbon

/// What the user does to ask for a fix: taps a modifier, or presses keys of their own choice.
public enum Trigger: Hashable, RawRepresentable, Sendable {
    case doubleShift, rightCommand, rightOption, own(Combination)

    /// Those that are taps.
    public static let taps = [Trigger.doubleShift, .rightCommand, .rightOption]

    /// As kept in the settings.
    public var rawValue: String {
        switch self {
        case .doubleShift: "doubleShift"
        case .rightCommand: "rightCommand"
        case .rightOption: "rightOption"
        case .own(let keys): keys.description
        }
    }
    public init?(rawValue: String) {
        guard let found = Self.taps.first(where: { $0.rawValue == rawValue }) ?? Combination(rawValue).map(Self.own) else { return nil }
        self = found
    }

    public var title: String {
        switch self {
        case .doubleShift: "Double-tap ⇧ Shift"
        case .rightCommand: "Tap right ⌘ Command"
        case .rightOption: "Tap right ⌥ Option"
        case .own(let keys): keys.description
        }
    }
    /// The same, as it reads in the middle of a sentence.
    public var gesture: String { own.map { "press \($0)" } ?? title.prefix(1).lowercased() + title.dropFirst() }

    public var own: Combination? { if case .own(let keys) = self { keys } else { nil } }

    var codes: Set<UInt16> {
        switch self {
        case .doubleShift: [56, 60]
        case .rightCommand: [54]
        case .rightOption: [61]
        case .own: []
        }
    }
    var taps: Int { self == .doubleShift ? 2 : 1 }
}

/// A key, alone or together with others, that the user picked as the shortcut.
public struct Combination: Hashable, LosslessStringConvertible, Sendable {
    public let code: UInt16
    /// The way Carbon writes them. Left and right are the same here, and Caps Lock and Fn do not count.
    public let modifiers: Int

    private static let held: [(flag: CGEventFlags, modifier: Int, name: String)] =
        [(.maskControl, controlKey, "⌃"), (.maskAlternate, optionKey, "⌥"), (.maskShift, shiftKey, "⇧"), (.maskCommand, cmdKey, "⌘")]

    /// Keys that type nothing, which is why they will do on their own. Not F18 and F19, which RTL Switch sends.
    private static let alone: [Int: String] = [kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5", kVK_F6: "F6", kVK_F7: "F7", kVK_F8: "F8", kVK_F9: "F9",
                                               kVK_F10: "F10", kVK_F11: "F11", kVK_F12: "F12", kVK_F13: "F13", kVK_F14: "F14", kVK_F15: "F15", kVK_F16: "F16", kVK_F17: "F17", kVK_F20: "F20"]
    /// Letters and digits in the order of their key codes, with gaps for everything else. Not what they type now, which may be Hebrew.
    private static let typing = Dictionary(uniqueKeysWithValues: "ASDFHGZXCV BQWERYT123465 97 80 OU IP LJ K    NM".enumerated().filter { $1 != " " }.map { ($0, String($1)) })

    public init(code: UInt16, flags: CGEventFlags) {
        self.code = code
        modifiers = Self.held.reduce(0) { flags.contains($1.flag) ? $0 | $1.modifier : $0 }
    }

    /// Not what types a letter, nor what everyone needs for something else. Option with a letter types too, so it takes one more.
    public var isUsable: Bool {
        if Self.alone[Int(code)] != nil { return true }
        guard let key = Self.typing[Int(code)], modifiers & (cmdKey | controlKey) != 0 else { return false }
        return modifiers != cmdKey || !"ACVXZQW".contains(key)
    }

    public var description: String {
        Self.held.filter { modifiers & $0.modifier != 0 }.map(\.name).joined() + (Self.alone[Int(code)] ?? Self.typing[Int(code)] ?? "?")
    }

    /// The opposite of `description`, or nil when it is nothing we would have written.
    public init?(_ description: String) {
        var key = Substring(description), flags: CGEventFlags = []
        for (flag, _, name) in Self.held where key.hasPrefix(name) { key.removeFirst(); flags.insert(flag) }
        guard let code = Self.alone.merging(Self.typing, uniquingKeysWith: { a, _ in a }).first(where: { $0.value == key })?.key else { return nil }
        self.init(code: UInt16(code), flags: flags)
        if !isUsable { return nil }
    }
}

/// Recognises a modifier tapped on its own: pressed and released quickly with nothing else in between.
public struct TapDetector {
    public var trigger: Trigger { didSet { interrupt() } }
    private var pressedAt: Double?, releasedAt: Double?, count = 0

    public init(trigger: Trigger) { self.trigger = trigger }

    /// Any other key or click means the modifier was being used for something.
    public mutating func interrupt() { (pressedAt, releasedAt, count) = (nil, nil, 0) }

    /// Returns true when the gesture completes.
    public mutating func modifier(_ code: UInt16, down: Bool, othersHeld: Bool, at time: Double) -> Bool {
        guard trigger.codes.contains(code), !othersHeld else { interrupt(); return false }
        if down {
            if let releasedAt, time - releasedAt > 0.3 { count = 0 }
            pressedAt = time
            return false
        }
        guard let start = pressedAt, time - start < 0.3 else { interrupt(); return false }
        pressedAt = nil
        releasedAt = time
        count += 1
        guard count == trigger.taps else { return false }
        interrupt()
        return true
    }
}
