import Foundation

/// A change to make in the text box: remove `delete` from before the caret, type `insert`, use `lang` from now on.
public struct Edit: Equatable {
    public var delete: String
    public var insert: String
    public var lang: Lang
}

/// Everything typed since the caret last jumped, and the logic for what a press of the shortcut does to it.
public final class Session {
    public private(set) var strokes: [Stroke] = []
    private var cycle: (options: [[Stroke]], index: Int)?
    private let layouts: Layouts, model: Model
    private let limit = 600

    public init(layouts: Layouts, model: Model) {
        self.layouts = layouts
        self.model = model
    }

    public var isEmpty: Bool { strokes.isEmpty }

    public func reset() { strokes = []; cycle = nil }

    public func type(code: UInt16, shift: Bool, caps: Bool, shown: String, current: Lang) {
        cycle = nil
        strokes.append(layouts.stroke(code: code, shift: shift, caps: caps, shown: shown, fallback: strokes.last?.lang ?? current))
        if strokes.count > limit { strokes.removeFirst(strokes.count - limit) }
    }

    public func backspace() {
        cycle = nil
        while let last = strokes.popLast(), last.shown.isEmpty {}
    }

    public func deleteWord() {
        cycle = nil
        while strokes.last?.isSpace == true { strokes.removeLast() }
        while let last = strokes.last, !last.isSpace { strokes.removeLast() }
    }

    /// Adopts text already in the box, for when we did not see it being typed.
    public func load(textBeforeCaret text: String) {
        reset()
        strokes = layouts.strokes(from: String(text.suffix(limit)))
    }

    /// First press: every word that looks wrong, wherever it is. Then, where they differ: only the end,
    /// everything typed in the last layout, and back to the original.
    public func press() -> Edit? {
        if cycle == nil {
            guard let run = lastRun() else { return nil }
            var options: [[Stroke]] = []
            for option in [repaired(strokes, pressedAtEnd: true), flip(from: smartStart(run)), flip(from: run.lowerBound)] {
                if text(option) != text(strokes), !options.contains(option) { options.append(option) }
            }
            guard !options.isEmpty else { return nil }
            cycle = (options + [strokes], -1)
        }
        return advance()
    }

    /// A selection is fixed the same way. If nothing in it looks wrong, the user knows better: flip all of it.
    public func press(selection text: String) -> Edit? {
        reset()
        let original = layouts.strokes(from: text)
        let everything = original.map { layouts.flip($0, to: $0.lang.other) }
        var options: [[Stroke]] = []
        for option in [repaired(original, pressedAtEnd: false), everything] where self.text(option) != text && !options.contains(option) {
            options.append(option)
        }
        guard let first = options.first else { return nil }
        strokes = first
        cycle = (options + [original], 0)
        return Edit(delete: "", insert: self.text(first), lang: first.last!.lang)
    }

    private func advance() -> Edit {
        cycle!.index = (cycle!.index + 1) % cycle!.options.count
        let next = cycle!.options[cycle!.index]
        let same = zip(strokes, next).prefix { $0 == $1 }.count
        let edit = Edit(delete: strokes[same...].map(\.shown).joined(), insert: next[same...].map(\.shown).joined(), lang: next.last!.lang)
        strokes = next
        return edit
    }

    private func text(_ s: [Stroke]) -> String { s.map(\.shown).joined() }

    /// What these keys spell in a language, whichever layout they were typed on.
    private func text(_ word: ArraySlice<Stroke>, as lang: Lang) -> String {
        word.map { $0.literal ? $0.shown : layouts.render($0.code, shift: $0.shift, caps: $0.caps, as: lang) }.joined()
    }

    private func flip(from start: Int) -> [Stroke] {
        strokes.enumerated().map { $0 < start ? $1 : layouts.flip($1, to: $1.lang.other) }
    }

    /// The trailing stretch typed in one layout. Having switched layouts on purpose is a hard boundary.
    private func lastRun() -> Range<Int>? {
        guard let lang = strokes.last(where: { !$0.literal && !$0.isSpace })?.lang else { return nil }
        let start = strokes.lastIndex { $0.lang != lang && !$0.isSpace }.map { $0 + 1 } ?? 0
        return start < strokes.count ? start..<strokes.count : nil
    }

    /// The most likely point where the layout started being wrong.
    private func smartStart(_ run: Range<Int>) -> Int {
        let list = words(in: strokes, run)
        guard let last = list.last else { return run.lowerBound }
        var best = last.lowerBound, bestScore = -Double.infinity, score = 0.0
        for (i, word) in list.enumerated().reversed() {
            score += min(max(gain(strokes[word]), -9), 9)
            // Being wrong from the very start is the usual accident.
            let total = i == 0 ? score + 3 : score
            if total > bestScore { (best, bestScore) = (i == 0 ? run.lowerBound : word.lowerBound, total) }
        }
        return best
    }

    /// What it takes, in nats of evidence, to believe something unusual happened. Chosen on everyday accidents, not mixed-up extremes;
    /// nearby values score about the same.
    public struct Costs {
        /// The writer changed language between two words.
        public var change = 2.0
        /// A stretch of words was typed on the wrong layout.
        public var mistake = 3.0
        /// Someone pressing the shortcut has usually just noticed the word they are on.
        public var atEnd = 2.0
        public init() {}
    }
    public var costs = Costs()

    /// Flips each word that was typed on the wrong layout. Words are judged together, not alone: the best
    /// overall reading wins, so a doubtful word follows its neighbours and correct ones are left as they are.
    private func repaired(_ s: [Stroke], pressedAtEnd: Bool) -> [Stroke] {
        let list = words(in: s, 0..<s.count).flatMap { sameLayout(s, $0) }
        guard !list.isEmpty else { return s }
        // Two readings of every word, kept as typed (0) or flipped (1), and the best path through them.
        let readings = list.map { word in [s[word.lowerBound].lang, s[word.lowerBound].lang.other].map { (lang: $0, text: text(s[word], as: $0)) } }
        /// Evidence from the word before, when both would be in one language and only a space apart.
        func link(_ i: Int, _ before: Int, _ now: Int) -> Double {
            let a = readings[i - 1][before], b = readings[i][now]
            return a.lang == b.lang && list[i - 1].upperBound < list[i].lowerBound ? model.link(a.text, b.text, b.lang) : 0
        }
        var score = [0.0, -costs.mistake], back: [[Int]] = []
        for (i, word) in list.enumerated() {
            let evidence = min(max(gain(s[word]), -25), 25) + (pressedAtEnd && i == list.count - 1 ? costs.atEnd : 0)
            if i > 0 {
                let sameLang = s[word.lowerBound].lang == s[list[i - 1].lowerBound].lang
                var next = [0.0, 0.0], from = [0, 0]
                for now in 0...1 {
                    let options = (0...1).map { before in
                        score[before] - ((now == before) == sameLang ? 0 : costs.change) - (now == 1 && before == 0 ? costs.mistake : 0) + link(i, before, now)
                    }
                    from[now] = options[1] > options[0] ? 1 : 0
                    next[now] = options[from[now]]
                }
                back.append(from)
                score = next
            }
            score[1] += evidence
        }
        var state = score[1] > score[0] ? 1 : 0, out = s
        for i in list.indices.reversed() {
            if state == 1 {
                for k in list[i] { out[k] = layouts.flip(s[k], to: s[k].lang.other) }
                // Spaces follow the word before them, so typing on continues in the right language.
                for k in list[i].upperBound..<(i + 1 < list.count ? list[i + 1].lowerBound : s.count) { out[k] = layouts.flip(s[k], to: s[k].lang.other) }
            }
            if i > 0 { state = back[i - 1][state] }
        }
        return out
    }

    /// Splits a word where the layout changed inside it, as in a Hebrew prefix on an English name.
    private func sameLayout(_ s: [Stroke], _ word: Range<Int>) -> [Range<Int>] {
        var out: [Range<Int>] = [], start = word.lowerBound
        for i in word where s[i].lang != s[start].lang { out.append(start..<i); start = i }
        return out + [start..<word.upperBound]
    }

    /// How much likelier these keys are in the other language, in nats.
    private func gain(_ word: ArraySlice<Stroke>) -> Double {
        let lang = word.first!.lang
        let here = text(word, as: lang), there = text(word, as: lang.other)
        guard here.contains(where: \.isLetter) || there.contains(where: \.isLetter) else { return 0 }
        var gain = model.logP(there, lang.other) - model.logP(here, lang)
        // Spelling alone is weaker evidence than a word we know. Names and rare words land here.
        if !model.knows(there, lang.other), !model.knows(here, lang) { gain /= 2 }
        // Hebrew has no capitals, so Shift+letter means English was intended.
        let capitals = word.count { $0.shift && !$0.literal && layouts.render($0.code, shift: true, caps: false, as: .en).first!.isLetter }
        return gain + Double(min(capitals, 2)) * (lang == .he ? 4 : -4)
    }

    private func words(in s: [Stroke], _ range: Range<Int>) -> [Range<Int>] {
        var out: [Range<Int>] = [], start: Int?
        for i in range {
            if s[i].isSpace { if let from = start { out.append(from..<i); start = nil } }
            else if start == nil { start = i }
        }
        if let from = start { out.append(from..<range.upperBound) }
        return out
    }
}

/// How many backspaces remove what was typed. The app may have autocorrected it, so trust the screen
/// when it is readable and recognisably the same text, and the keys otherwise.
public func deletionCount(typed: String, onScreen: String?) -> Int {
    guard let screen = onScreen, !typed.isEmpty, !screen.hasSuffix(typed) else { return backspaces(typed) }
    let wanted = typed.split(whereSeparator: \.isWhitespace).count
    guard wanted > 0 else { return backspaces(typed) }
    var count = 0, seen = 0, inWord = false
    for c in screen.reversed() {
        if c.isWhitespace {
            if inWord, seen == wanted { break }
            inWord = false
        } else if !inWord { inWord = true; seen += 1 }
        count += 1
    }
    let tail = String(screen.suffix(count))
    let same = seen == wanted && distance(typed, tail) * 5 <= max(typed.count, tail.count) * 3
    return backspaces(same ? tail : typed)
}

/// One per visible character, plus one per Hebrew vowel point or shin dot: text boxes remove those separately.
private func backspaces(_ text: String) -> Int {
    text.count + text.reduce(0) { $0 + $1.unicodeScalars.dropFirst().count { (0x0591...0x05C7).contains($0.value) } }
}

private func distance(_ a: String, _ b: String) -> Int {
    let a = Array(a), b = Array(b)
    var row = Array(0...b.count)
    for i in a.indices {
        var diagonal = row[0]
        row[0] = i + 1
        for j in b.indices {
            let next = min(row[j] + 1, row[j + 1] + 1, diagonal + (a[i] == b[j] ? 0 : 1))
            diagonal = row[j + 1]
            row[j + 1] = next
        }
    }
    return row[b.count]
}
