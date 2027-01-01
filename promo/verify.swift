// Plays the video's keystrokes through Hafuch's real engine and checks every before/after shown on screen.
import Foundation
@main struct Verify {
  static func main() throws {
    let layouts = Layouts()!, model = try Model(contentsOf: URL(fileURLWithPath: CommandLine.arguments[1]))
    var bad = 0
    func check(_ name: String, _ parts: [(String, Lang)], before: String, after: String, then: Lang) {
      let s = Session(layouts: layouts, model: model); var screen = ""
      for (meant, layout) in parts { for k in layouts.strokes(from: meant) {
        let shown = k.literal ? k.shown : layouts.printed(k.code, shift: k.shift, on: layout)
        s.type(code: k.code, shift: k.shift, caps: false, shown: shown, current: layout); screen += shown } }
      let typed = screen, e = s.press()!
      screen.unicodeScalars.removeLast(e.delete.unicodeScalars.count); screen += e.insert
      let ok = typed == before && screen == after && e.lang == then; if !ok { bad += 1 }
      print(ok ? "ok  " : "FAIL", name, "|", typed, "->", screen, "| keyboard now", e.lang.rawValue)
    }
    check("mom", [("אמא אני בהריון", .en)], before: "tnt tbh cvrhui", after: "אמא אני בהריון", then: .he)
    check("dev", [("עשיתי ", .he), ("deploy", .en), (" ועכשיו ", .he), ("everything is down", .he)],
          before: "עשיתי deploy ועכשיו קהקרטאיןמע ןד גם׳מ", after: "עשיתי deploy ועכשיו everything is down", then: .en)
    check("mom's reply", [("מזל טוב!!!", .en)], before: "nzk yuc!!!", after: "מזל טוב!!!", then: .he)
    exit(bad == 0 ? 0 : 1)
  }
}
