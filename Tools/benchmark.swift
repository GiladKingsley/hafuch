import Foundation

/// Run through Tools/benchmark.py. Types everyday accidents into the real engine and counts the lines that come out exactly right.
@main struct Benchmark {
    typealias Part = (text: String, layout: Lang)

    static func main() throws {
        let args = CommandLine.arguments, runs = Int(args[4])!
        guard let layouts = Layouts() else { fatalError("needs an English and a Hebrew layout enabled") }
        let model = try Model(contentsOf: URL(fileURLWithPath: args[1]))
        let lines = try [Lang.en: args[2], .he: args[3]].mapValues { try String(contentsOfFile: $0, encoding: .utf8).split(separator: "\n").map { $0.split(separator: " ") } }

        func flipped(_ word: ArraySlice<Stroke>) -> [Stroke] { word.map { layouts.flip($0, to: $0.lang.other) } }
        func text(_ strokes: some Sequence<Stroke>) -> String { strokes.map(\.shown).joined() }
        /// Decides word by word, looking at nothing else.
        func eachWord(_ strokes: [Stroke], flipIf wrong: (_ typed: (String, Lang), _ other: (String, Lang)) -> Bool) -> String {
            strokes.split(omittingEmptySubsequences: false) { $0.isSpace }.map { word in
                guard let lang = word.first?.lang else { return "" }
                let other = text(flipped(word))
                return wrong((text(word), lang), (other, lang.other)) ? other : text(word)
            }.joined(separator: " ")
        }
        let ways: [(name: String, fix: ([Stroke], Session) -> String)] = [
            ("flip everything", { strokes, _ in text(flipped(strokes[...])) }),
            // No model: flip whatever is not among the 30,000 commonest words of its language.
            ("word list", { strokes, _ in eachWord(strokes) { typed, _ in !model.knows(typed.0, typed.1) } }),
            // The model, but without looking at the rest of the line.
            ("each word alone", { strokes, _ in eachWord(strokes) { model.logP($1.0, $1.1) > model.logP($0.0, $0.1) } }),
            ("Hafuch", { _, session in _ = session.press(); return text(session.strokes) }),
        ]

        /// Nobody presses anything: words are fixed after each space and when the typing stops, and the layout follows.
        func asYouType(_ parts: [Part]) -> (text: String, fixes: Int) {
            let session = Session(layouts: layouts, model: model)
            var layout = Lang.en, fixes = 0
            func look(paused: Bool) {
                guard let fix = session.automaticFix(paused: paused) else { return }
                session.accept(fix)
                (layout, fixes) = (fix.edit.lang, fixes + 1)
            }
            for (j, p) in parts.enumerated() {
                layout = p.layout
                for k in layouts.strokes(from: (j > 0 ? " " : "") + p.text) {
                    session.type(code: k.code, shift: k.shift, caps: false, shown: k.literal ? k.shown : layouts.printed(k.code, shift: k.shift, on: layout), current: layout)
                    if k.isSpace { look(paused: false) }
                }
            }
            look(paused: true)
            return (text(session.strokes), fixes)
        }

        var seed: UInt64 = 991
        func random(_ n: Int) -> Int { seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17; return Int(seed % UInt64(n)) }
        /// A few words in a row from some sentence, typed on the right or the wrong layout.
        func part(_ meant: Lang, wrong: Bool, upTo most: Int) -> Part {
            let words = lines[meant]![random(lines[meant]!.count)], n = 1 + random(min(most, words.count)), at = random(words.count - n + 1)
            return (words[at..<(at + n)].joined(separator: " "), wrong ? meant.other : meant)
        }
        let accidents: [(name: String, make: (Lang) -> [Part])] = [
            // The names match the README, which shows an example of each.
            ("all of it is wrong", { [part($0, wrong: true, upTo: 6)] }),
            ("forgot to switch", { [part($0, wrong: false, upTo: 5), part($0.other, wrong: true, upTo: 4)] }),
            ("noticed midway", { [part($0, wrong: true, upTo: 4), part($0, wrong: false, upTo: 4)] }),
            ("missed one switch", { [part($0, wrong: false, upTo: 3), part($0.other, wrong: false, upTo: 3), part($0, wrong: false, upTo: 3), part($0.other, wrong: true, upTo: 3)] }),
        ]

        func row(_ cells: [String]) { print(cells[0].padding(toLength: 30, withPad: " ", startingAt: 0) + cells.dropFirst().map { String(repeating: " ", count: max(0, 17 - $0.count)) + $0 }.joined()) }
        row(["% of lines exactly right"] + ways.map(\.name) + ["as you type"])
        for accident in accidents {
            var right = ways.map { _ in 0 } + [0]
            for i in 0..<runs {
                let parts = accident.make(i % 2 == 0 ? .en : .he), session = Session(layouts: layouts, model: model)
                for (j, p) in parts.enumerated() {
                    for k in layouts.strokes(from: (j > 0 ? " " : "") + p.text) {
                        session.type(code: k.code, shift: k.shift, caps: false, shown: k.literal ? k.shown : layouts.printed(k.code, shift: k.shift, on: p.layout), current: p.layout)
                    }
                }
                let typed = session.strokes, meant = parts.map(\.text).joined(separator: " ")
                for (w, way) in ways.enumerated() where way.fix(typed, session) == meant { right[w] += 1 }
                if asYouType(parts).text == meant { right[ways.count] += 1 }
            }
            row([accident.name] + right.map { String(format: "%.1f", Double($0) * 100 / Double(runs)) })
        }

        // Text that was right all along, where any fix is a mistake.
        var words = 0, mistakes = 0
        for (lang, all) in lines { for line in all { words += line.count; mistakes += asYouType([(line.joined(separator: " "), lang)]).fixes } }
        print("\nCorrect text changed as you type: \(mistakes) times in \(words) words")
    }
}
