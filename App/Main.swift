import AppKit

@main enum Main {
    @MainActor static func main() {
        let app = NSApplication.shared, delegate = Hafuch()
        app.setActivationPolicy(.accessory)
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}
