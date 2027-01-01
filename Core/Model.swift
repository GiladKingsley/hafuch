import Foundation

/// Scores how plausible text is in each language: common words, letter trigrams, and which words go together.
/// Tools/train.py writes the file and describes its layout. It is read in place, never unpacked.
public final class Model {
    /// Sorted hashes followed by one byte of value for each.
    private struct Lookup {
        let data: Data, start: Int, count: Int
        func callAsFunction(_ text: String) -> UInt8? {
            var hash: UInt32 = 0x811C_9DC5
            for byte in text.utf8 { hash = (hash ^ UInt32(byte)) &* 0x0100_0193 }
            return data.withUnsafeBytes { raw in
                var low = 0, high = count
                while low < high {
                    let middle = (low + high) / 2, found = UInt32(littleEndian: raw.loadUnaligned(fromByteOffset: start + middle * 4, as: UInt32.self))
                    if found == hash { return raw[start + count * 4 + middle] }
                    if found < hash { low = middle + 1 } else { high = middle }
                }
                return nil
            }
        }
    }
    private struct Table { let index: [Character: Int], size: Int, trigrams: Int, words: Lookup, links: Lookup }
    private struct Damaged: Error {}
    private let data: Data
    private let tables: [Lang: Table]
    private static let edge = CharacterSet(charactersIn: "',./;-!?():#\"[]{}0123456789")

    public init(contentsOf url: URL) throws {
        let data = try Data(contentsOf: url, options: .mappedIfSafe)
        var tables: [Lang: Table] = [:], at = 0
        for lang in [Lang.en, .he] {
            guard data.count >= at + 16 else { throw Damaged() }
            let sizes = data.withUnsafeBytes { raw in (0..<4).map { Int(UInt32(littleEndian: raw.loadUnaligned(fromByteOffset: at + $0 * 4, as: UInt32.self))) } }
            let letters = at + 16, trigrams = letters + sizes[0], words = trigrams + sizes[1], links = words + sizes[2] * 5
            at = links + sizes[3] * 5
            guard data.count >= at, let alphabet = String(data: data[letters..<trigrams], encoding: .utf8) else { throw Damaged() }
            let index = Dictionary(uniqueKeysWithValues: alphabet.enumerated().map { ($1, $0) }), size = index.count
            guard sizes[1] == size * size * size else { throw Damaged() }
            tables[lang] = Table(index: index, size: size, trigrams: trigrams, words: Lookup(data: data, start: words, count: sizes[2]),
                                 links: Lookup(data: data, start: links, count: sizes[3]))
        }
        self.data = data
        self.tables = tables
    }

    /// Natural-log probability of the word being written in this language.
    public func logP(_ word: String, _ lang: Lang) -> Double {
        guard let t = tables[lang] else { return 0 }
        let text = Self.normalise(word)
        var a = 0, b = 0, cost = 0
        for c in text.map({ t.index[$0] ?? ($0.isNumber ? 3 : 2) }) + [1] {
            cost += Int(data[t.trigrams + (a * t.size + b) * t.size + c])
            (a, b) = (b, c)
        }
        let spelled = -Double(cost) / 16
        let core = text.trimmingCharacters(in: Self.edge)
        guard let known = t.words(core) else { return spelled + log(0.5) }
        // Nobody starts a word with a comma, but ת is on the comma key, so ",cut" must not pass for "cut".
        let oddStart = text.first.map { ",;".contains($0) } ?? false
        let listed = -Double(known) / 16 - 3 * Double(text.count - core.count) - (oddStart ? 9 : 0)
        let top = max(spelled, listed)
        return top + log(0.5 * (exp(spelled - top) + exp(listed - top)))
    }

    public func knows(_ word: String, _ lang: Lang) -> Bool { tables[lang]?.words(Self.core(word)) != nil }

    /// How much likelier than chance, in nats, these words are to stand side by side. Zero when we cannot tell.
    /// This settles words that are real in both languages: "do" and גם are the same keys, but only one goes before "you".
    public func link(_ a: String, _ b: String, _ lang: Lang) -> Double {
        tables[lang]?.links(Self.core(a) + " " + Self.core(b)).map { Double(Int8(bitPattern: $0)) / 16 } ?? 0
    }

    private static func core(_ word: String) -> String { normalise(word).trimmingCharacters(in: edge) }

    private static func normalise(_ s: String) -> String {
        var out = ""
        for u in s.lowercased().unicodeScalars {
            switch u {
            case "׳", "’", "‘": out += "'"
            case "״", "“", "”": out += "\""
            case "־", "–": out += "-"
            case "…": out += "."
            case "\u{0591}"..."\u{05C7}": break
            default: out.unicodeScalars.append(u)
            }
        }
        return out
    }
}
