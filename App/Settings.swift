import AppKit
import Observation

/// What the user has chosen, kept in UserDefaults.
@MainActor @Observable final class Settings {
    @ObservationIgnored private let store = UserDefaults.standard
    /// Whether macOS lets us read and type.
    var allowed = false { didSet { shortcutChanged() } }

    var trigger: Trigger { didSet { store.set(trigger.rawValue, forKey: "trigger"); shortcutChanged() } }
    /// Waiting for the keys of a new shortcut.
    var picking = false { didSet { shortcutChanged() } }
    @ObservationIgnored var shortcutChanged: () -> Void = {}
    /// Whether tapping Shift and the like is for macOS, as far as we last looked.
    var stickyKeys = false
    /// Fix text without being asked.
    var automatic: Bool { didSet { store.set(automatic, forKey: "automatic") } }
    /// Apps switched on or off by hand, by bundle identifier; the rest follow `codeApps`.
    private var quietChoices: [String: Bool] { didSet { store.set(quietChoices, forKey: "quietApps") } }

    init() {
        trigger = Trigger(rawValue: store.string(forKey: "trigger") ?? "") ?? .doubleShift
        automatic = store.bool(forKey: "automatic")
        quietChoices = store.dictionary(forKey: "quietApps") as? [String: Bool] ?? [:]
    }

    /// Where commands and code are written, which is where a guess is likeliest to be wrong and hardest to notice.
    /// Also windows onto other computers, which do their own typing, and Spotlight, whose suggestions get in the way of backspaces.
    private static let codeApps = ["com.apple.Terminal", "com.googlecode.iterm2", "com.mitchellh.ghostty", "dev.warp.Warp-Stable", "net.kovidgoyal.kitty",
                                   "org.alacritty", "com.github.wez.wezterm", "co.zeit.hyper", "com.apple.dt.Xcode", "com.microsoft.VSCode", "com.vscodium",
                                   "com.todesktop.230313mzl4w4u92", "com.exafunction.windsurf", "dev.zed.Zed", "com.sublimetext.4", "com.panic.Nova",
                                   "org.vim.MacVim", "org.gnu.Emacs", "com.apple.ScreenSharing", "com.microsoft.rdc.macos", "com.parallels.desktop.console",
                                   "com.utmapp.UTM", "com.vmware.fusion", "com.apple.Spotlight"]

    /// Whether to wait to be asked in this app.
    func isQuiet(_ app: String?) -> Bool {
        guard let app else { return false }
        return quietChoices[app] ?? (Self.codeApps.contains(app) || app.hasPrefix("com.jetbrains."))
    }

    func setQuiet(_ app: String, _ quiet: Bool) { quietChoices[app] = quiet }

    /// The quiet apps that are on this Mac.
    var quietApps: [(id: String, url: URL)] {
        Set(Self.codeApps).union(quietChoices.keys).filter(isQuiet)
            .compactMap { id in NSWorkspace.shared.urlForApplication(withBundleIdentifier: id).map { (id, $0) } }
            .sorted { $0.url.lastPathComponent.localizedStandardCompare($1.url.lastPathComponent) == .orderedAscending }
    }
}
