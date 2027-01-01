import Foundation

public enum Trigger: String, CaseIterable, Sendable {
    case doubleShift, rightCommand, rightOption

    public var title: String {
        switch self {
        case .doubleShift: "Double-tap ⇧ Shift"
        case .rightCommand: "Tap right ⌘ Command"
        case .rightOption: "Tap right ⌥ Option"
        }
    }
    var codes: Set<UInt16> {
        switch self {
        case .doubleShift: [56, 60]
        case .rightCommand: [54]
        case .rightOption: [61]
        }
    }
    var taps: Int { self == .doubleShift ? 2 : 1 }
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
