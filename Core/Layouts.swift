import Carbon
import Foundation

public enum Lang: String, Sendable {
    case en, he
    public var other: Lang { self == .en ? .he : .en }
}

/// One physical key press. Keeping the key instead of the character is what makes flipping lossless:
/// Shift+H on the Hebrew layout prints nothing, but we still know it was a capital H.
public struct Stroke: Equatable, Sendable {
    public var code: UInt16
    public var shift = false
    public var caps = false
    public var lang: Lang
    /// What this key put on screen.
    public var shown: String
    /// Not reachable from both layouts (emoji, ⌥-characters); passes through a flip untouched.
    public var literal = false

    public var isSpace: Bool { shown.allSatisfy(\.isWhitespace) && !shown.isEmpty }
}

/// The user's real English and Hebrew layouts, read from the system.
public struct Layouts {
    public let en: TISInputSource, he: TISInputSource
    private var plain: [Lang: [UInt16: String]] = [:]
    private var shifted: [Lang: [UInt16: String]] = [:]
    private var reverse: [Lang: [Character: (code: UInt16, shift: Bool)]] = [:]

    public init?() {
        let all = TISCreateInputSourceList(nil, false)?.takeRetainedValue() as? [TISInputSource] ?? []
        func pick(_ lang: String) -> (TISInputSource, Data)? {
            for source in all {
                guard let data = Self.property(source, kTISPropertyUnicodeKeyLayoutData) as? Data,
                      let langs = Self.property(source, kTISPropertyInputSourceLanguages) as? [String],
                      langs.first == lang else { continue }
                return (source, data)
            }
            return nil
        }
        guard let (en, enData) = pick("en"), let (he, heData) = pick("he") else { return nil }
        self.en = en
        self.he = he
        for (lang, data) in [(Lang.en, enData), (.he, heData)] {
            for code in UInt16(0)...50 where ![36, 48].contains(code) {
                let p = Self.translate(data, code, 0), s = Self.translate(data, code, UInt32(shiftKey >> 8))
                plain[lang, default: [:]][code] = p
                shifted[lang, default: [:]][code] = s
                if s.count == 1, reverse[lang]?[Character(s)] == nil { reverse[lang, default: [:]][Character(s)] = (code, true) }
            }
            // Unshifted keys win when a character can be typed both ways.
            for (code, p) in plain[lang]! where p.count == 1 { reverse[lang]![Character(p)] = (code, false) }
        }
    }

    public func source(_ lang: Lang) -> TISInputSource { lang == .en ? en : he }

    public static func currentLang() -> Lang {
        guard let source = TISCopyCurrentKeyboardInputSource()?.takeRetainedValue(),
              let langs = property(source, kTISPropertyInputSourceLanguages) as? [String] else { return .en }
        return langs.first == "he" ? .he : .en
    }

    /// What the key means in a language, as someone typing that language would intend it.
    public func render(_ code: UInt16, shift: Bool, caps: Bool, as lang: Lang) -> String {
        let upper = shifted[.en]?[code] ?? ""
        let isLetter = upper.count == 1 && upper.first!.isLetter
        let useShift: Bool
        switch lang {
        case .en: useShift = shift || (caps && isLetter)
        case .he: useShift = shift && !isLetter  // Hebrew has no capitals, so Shift+letter is just the letter.
        }
        return (useShift ? shifted : plain)[lang]?[code] ?? ""
    }

    /// What the key literally prints on a layout, oddities included (Hebrew Shift+letter is mostly blank).
    public func printed(_ code: UInt16, shift: Bool, on lang: Lang) -> String {
        (shift ? shifted : plain)[lang]?[code] ?? ""
    }

    /// What pressing the key types right now, Caps Lock included: on the Hebrew layout that gives lowercase English.
    public func typed(_ code: UInt16, shift: Bool, caps: Bool, on lang: Lang) -> String {
        switch (lang, caps) {
        case (.en, _): render(code, shift: shift, caps: caps, as: .en)
        case (.he, true): plain[.en]?[code] ?? ""
        case (.he, false): printed(code, shift: shift, on: .he)
        }
    }

    public func flip(_ s: Stroke, to lang: Lang) -> Stroke {
        guard !s.literal, s.lang != lang else { return s }
        var out = s
        out.lang = lang
        out.shown = render(s.code, shift: s.shift, caps: s.caps, as: lang)
        return out
    }

    /// Records a live key press. The character itself reveals the layout; keys that print the same
    /// in both (space, digits) take the language of what came before.
    public func stroke(code: UInt16, shift: Bool, caps: Bool, shown: String, fallback: Lang) -> Stroke {
        let asEn = render(code, shift: shift, caps: caps, as: .en)
        let asHe = printed(code, shift: shift, on: .he)
        switch (shown == asEn, shown == asHe) {
        case (true, true): return Stroke(code: code, shift: shift, caps: caps, lang: fallback, shown: shown)
        case (true, false): return Stroke(code: code, shift: shift, caps: caps, lang: .en, shown: shown)
        case (false, true): return Stroke(code: code, shift: shift, caps: false, lang: .he, shown: shown)
        // Caps Lock on the Hebrew layout types lowercase English.
        case (false, false) where caps && shown == plain[.en]?[code]:
            return Stroke(code: code, shift: false, caps: false, lang: .en, shown: shown)
        default: return Stroke(code: code, lang: fallback, shown: shown, literal: true)
        }
    }

    /// Rebuilds key presses from text we did not see being typed.
    public func strokes(from text: String) -> [Stroke] {
        var words: [(chars: [Character], lang: Lang?)] = []
        for c in text {
            if let last = words.last, last.chars.last!.isWhitespace == c.isWhitespace { words[words.count - 1].chars.append(c) }
            else { words.append(([c], nil)) }
        }
        for i in words.indices {
            let he = words[i].chars.filter(Self.isHebrew).count
            let en = words[i].chars.filter { $0.isASCII && $0.isLetter }.count
            words[i].lang = he + en == 0 ? nil : he >= en ? .he : .en
        }
        var current = words.first { $0.lang != nil }?.lang ?? .en
        return words.flatMap { word -> [Stroke] in
            current = word.lang ?? current
            return word.chars.map { c in
                let lang: Lang = Self.isHebrew(c) ? .he : c.isASCII && c.isLetter ? .en : current
                guard let key = reverse[lang]?[c] else { return Stroke(code: 0, lang: lang, shown: String(c), literal: true) }
                return Stroke(code: key.code, shift: key.shift, lang: lang, shown: String(c))
            }
        }
    }

    public static func isHebrew(_ c: Character) -> Bool { c.unicodeScalars.contains { (0x05D0...0x05EA).contains($0.value) } }

    private static func property(_ source: TISInputSource, _ key: CFString) -> AnyObject? {
        TISGetInputSourceProperty(source, key).map { Unmanaged<AnyObject>.fromOpaque($0).takeUnretainedValue() }
    }

    private static func translate(_ data: Data, _ code: UInt16, _ modifiers: UInt32) -> String {
        data.withUnsafeBytes { raw in
            let layout = raw.bindMemory(to: UCKeyboardLayout.self).baseAddress!
            var dead: UInt32 = 0, length = 0
            var buffer = [UniChar](repeating: 0, count: 8)
            UCKeyTranslate(layout, code, UInt16(kUCKeyActionDown), modifiers, UInt32(LMGetKbdType()),
                           OptionBits(kUCKeyTranslateNoDeadKeysMask), &dead, buffer.count, &length, &buffer)
            return String(utf16CodeUnits: buffer, count: length)
        }
    }
}
