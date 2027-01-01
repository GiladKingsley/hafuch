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
    /// What repeated presses go through. The last option is always the text as it was.
    /// `forgiven` are the declined words that the option now showing flips.
    private var cycle: (options: [[Stroke]], index: Int, forgiven: Set<String>)?
    /// An automatic fix that is still the last thing that happened.
    private var justFixed: (word: String, at: Int, lang: Lang)?
    /// A word the user erased right after we fixed it, as it was typed, and where it stood.
    private var erased: (word: String, at: Int)?
    private var leaveAlone = false, declined: Set<String> = []
    /// We already fixed something in this text, so the writer is not minding the layout.
    private var fixedBefore = false
    /// Everything as it was before the last fix.
    private var replaced = ""
    private let layouts: Layouts, model: Model
    private let limit = 600

    public init(layouts: Layouts, model: Model) {
        self.layouts = layouts
        self.model = model
    }

    public var isEmpty: Bool { strokes.isEmpty }

    public func reset() { strokes = []; cycle = nil; justFixed = nil; erased = nil; leaveAlone = false; fixedBefore = false }

    public func type(code: UInt16, shift: Bool, caps: Bool, shown: String, current: Lang) {
        cycle = nil; justFixed = nil
        strokes.append(layouts.stroke(code: code, shift: shift, caps: caps, shown: shown, fallback: strokes.last?.lang ?? current))
        if strokes.count > limit { strokes.removeFirst(strokes.count - limit) }
    }

    public func backspace() {
        cycle = nil
        while let last = strokes.popLast(), last.shown.isEmpty {}
        noteErased()
    }

    public func deleteWord() {
        cycle = nil
        while strokes.last?.isSpace == true { strokes.removeLast() }
        while let last = strokes.last, !last.isSpace { strokes.removeLast() }
        noteErased()
    }

    /// Erasing the whole word we fixed is usually a change of mind. Only typing it again says it should not have been fixed.
    private func noteErased() { if let fix = justFixed, strokes.count <= fix.at { erased = (fix.word, fix.at); justFixed = nil } }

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
            for option in [repaired(strokes, pressedAtEnd: true).text, flip(from: smartStart(run)), flip(from: run.lowerBound)] {
                if text(option) != text(strokes), !options.contains(option) { options.append(option) }
            }
            guard !options.isEmpty else { return nil }
            cycle = (options + [strokes], -1, [])
        }
        return advance()
    }

    /// A selection is fixed the same way. If nothing in it looks wrong, the user knows better: flip all of it.
    public func press(selection text: String) -> Edit? {
        reset()
        let original = layouts.strokes(from: text)
        let everything = original.map { layouts.flip($0, to: $0.lang.other) }
        var options: [[Stroke]] = []
        for option in [repaired(original, pressedAtEnd: false).text, everything] where self.text(option) != text && !options.contains(option) {
            options.append(option)
        }
        guard let first = options.first else { return nil }
        strokes = first
        cycle = (options + [original], 0, [])
        forgive()
        return Edit(delete: "", insert: self.text(first), lang: first.last!.lang)
    }

    /// How sure to be, in nats, before changing text nobody asked us to change, and once we have had to in this text.
    /// Higher leaves a lone wrong word standing until more follow; these wrongly change about one word in 650,000, and one in 80,000.
    private static let sure = 9.0, sureAgain = 7.0

    /// A fix nobody asked for yet. Nothing changes until it is accepted.
    public struct Proposal {
        public let edit: Edit
        /// What we know comes before the change. With nothing, there may be a word it belongs to that we did not see.
        public let before: String
        /// What an app that has not caught up with the last fix still shows.
        public let replaced: String
        fileprivate let text: [Stroke], word: String, at: Int, lang: Lang
    }

    /// For fixing as the user types: after each space, and when typing pauses. Nil unless the newest word is almost
    /// certainly on the wrong layout. `paused` also judges a word with no space after it yet.
    public func automaticFix(paused: Bool) -> Proposal? {
        guard !leaveAlone, cycle == nil else { return nil }
        // A word still being typed is not judged, but goes along with the one before it.
        let end = paused ? strokes.count : strokes.lastIndex(where: \.isSpace) ?? 0
        let judged = Array(strokes[..<end])
        guard let last = words(in: judged, 0..<end).last, !hasForeignLetters(judged[last]) else { return nil }
        let word = text(Array(judged[last])), lang = judged[last.upperBound - 1].lang, meant = text(judged[last], as: lang.other)
        if let erased, erased == (word, last.lowerBound) { decline(word) }
        // Symbols and scraps of code are not worth a guess.
        let letters = meant.count(where: \.isLetter)
        guard letters > 1, letters * 2 >= meant.count, !declined.contains(word) else { return nil }
        let (fixed, lead) = repaired(judged, pressedAtEnd: false, mistake: fixedBefore ? 1 : nil)
        guard lead > (fixedBefore ? Self.sureAgain : Self.sure) else { return nil }
        let next = fixed + strokes[end...].map { $0.lang == lang ? layouts.flip($0, to: lang.other) : $0 }
        let edit = change(to: next)
        return Proposal(edit: edit, before: String(text(strokes).dropLast(edit.delete.count)), replaced: replaced, text: next, word: word, at: last.lowerBound, lang: lang)
    }

    /// Takes a proposal made since the last key. The next press goes back to the original.
    public func accept(_ fix: Proposal) {
        cycle = ([fix.text, strokes], 0, [])
        replaced = text(strokes)
        strokes = fix.text
        justFixed = (fix.word, fix.at, fix.lang)
        fixedBefore = true
    }

    /// The user took an automatic fix back: leave this text alone, and that word until they flip it themselves or we quit.
    /// Returns the layout they were on. Undoing their own flip only brings back what it made us forget.
    @discardableResult public func declineFix() -> Lang? {
        declined.formUnion(cycle?.forgiven ?? [])
        guard let fix = justFixed else { return nil }
        decline(fix.word)
        return fix.lang
    }

    private func decline(_ word: String) {
        declined.insert(word)
        justFixed = nil
        erased = nil
        fixedBefore = false
        leaveAlone = true
    }

    private func advance() -> Edit {
        cycle!.index = (cycle!.index + 1) % cycle!.options.count
        let next = cycle!.options[cycle!.index]
        // Having gone back to the original, they want it that way.
        leaveAlone = cycle!.index == cycle!.options.count - 1
        if leaveAlone { declineFix() }
        let edit = change(to: next)
        strokes = next
        forgive()
        return edit
    }

    /// Flipping a word by hand says that fixing it is right after all, unless the next press turns it back.
    private func forgive() {
        let original = cycle!.options.last!
        let flipped = words(in: original, original.indices).filter { text(Array(original[$0])) != text(Array(strokes[$0])) }
        declined.formUnion(cycle!.forgiven)
        cycle!.forgiven = declined.intersection(flipped.map { text(Array(original[$0])) })
        declined.subtract(cycle!.forgiven)
    }

    private func change(to next: [Stroke]) -> Edit {
        let same = zip(strokes, next).prefix { $0 == $1 }.count
        return Edit(delete: text(Array(strokes[same...])), insert: text(Array(next[same...])), lang: next.last!.lang)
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
    /// `lead` is how far ahead, in nats, the best reading with the last word flipped is of the best one without.
    private func repaired(_ s: [Stroke], pressedAtEnd: Bool, mistake: Double? = nil) -> (text: [Stroke], lead: Double) {
        let mistake = mistake ?? costs.mistake
        let list = words(in: s, 0..<s.count).flatMap { sameLayout(s, $0) }
        guard !list.isEmpty else { return (s, -.infinity) }
        // Two readings of every word, kept as typed (0) or flipped (1), and the best path through them.
        let readings = list.map { word in [s[word.lowerBound].lang, s[word.lowerBound].lang.other].map { (lang: $0, text: text(s[word], as: $0)) } }
        /// Evidence from the word before, when both would be in one language and only a space apart.
        func link(_ i: Int, _ before: Int, _ now: Int) -> Double {
            let a = readings[i - 1][before], b = readings[i][now]
            return a.lang == b.lang && list[i - 1].upperBound < list[i].lowerBound ? model.link(a.text, b.text, b.lang) : 0
        }
        var score = [0.0, -mistake], back: [[Int]] = []
        for (i, word) in list.enumerated() {
            let evidence = min(max(gain(s[word]), -25), 25) + (pressedAtEnd && i == list.count - 1 ? costs.atEnd : 0)
            if i > 0 {
                let sameLang = s[word.lowerBound].lang == s[list[i - 1].lowerBound].lang
                var next = [0.0, 0.0], from = [0, 0]
                for now in 0...1 {
                    let options = (0...1).map { before in
                        score[before] - ((now == before) == sameLang ? 0 : costs.change) - (now == 1 && before == 0 ? mistake : 0) + link(i, before, now)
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
        return (out, score[1] - score[0])
    }

    /// Splits a word where the layout changed inside it, as in a Hebrew prefix on an English name.
    private func sameLayout(_ s: [Stroke], _ word: Range<Int>) -> [Range<Int>] {
        var out: [Range<Int>] = [], start = word.lowerBound
        for i in word where s[i].lang != s[start].lang { out.append(start..<i); start = i }
        return out + [start..<word.upperBound]
    }

    /// Letters neither layout types, such as Russian or Arabic.
    private func hasForeignLetters(_ word: ArraySlice<Stroke>) -> Bool { word.contains { $0.literal && $0.shown.contains(where: \.isLetter) } }

    /// How much likelier these keys are in the other language, in nats.
    private func gain(_ word: ArraySlice<Stroke>) -> Double {
        guard !hasForeignLetters(word) else { return 0 }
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
public func deletionCount(typed: String, onScreen: String?) -> Int { onScreen.flatMap { foundCount(typed: typed, onScreen: $0) } ?? backspaces(typed) }

/// The same, or nil when the screen does not end with anything like what was typed. `earlier` is what we know came before it,
/// and `replaced` is what stood there until a moment ago.
public func foundCount(typed: String, onScreen screen: String, after earlier: String = "", replaced: String = "") -> Int? {
    if typed.isEmpty || screen.hasSuffix(typed) { return backspaces(typed) }
    // Everything but the last few keys: a slow app, which will have caught up by the time our backspaces reach it.
    if (1..<typed.count).contains(where: { screen.hasSuffix(typed.dropLast($0)) }) { return backspaces(typed) }
    // Some are further behind than that, browsers above all, and still show the words before.
    for known in [earlier + typed, replaced] {
        for late in 0..<40 where late < known.count {
            let seen = known.dropLast(late)
            if screen == seen || seen.count > 5 && screen.hasSuffix(seen.suffix(12)) { return backspaces(typed) }
        }
    }
    guard screen.last?.isWhitespace == typed.last?.isWhitespace else { return nil }
    let wanted = typed.split(whereSeparator: \.isWhitespace).count
    guard wanted > 0 else { return nil }
    var count = 0, seen = 0, inWord = false
    for c in screen.reversed() {
        if c.isWhitespace {
            if inWord, seen == wanted { break }
            inWord = false
        } else if !inWord { inWord = true; seen += 1 }
        count += 1
    }
    let tail = String(screen.suffix(count))
    return seen == wanted && distance(typed, tail) * 5 <= max(typed.count, tail.count) * 3 ? backspaces(tail) : nil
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
