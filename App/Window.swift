import ServiceManagement
import SwiftUI
import UniformTypeIdentifiers

/// The settings window.
struct SettingsView: View {
    @Bindable var settings: Settings
    let allow: () -> Void
    @State private var atLogin = SMAppService.mainApp.status == .enabled
    @State private var sample = ""
    @State private var listing = false
    @FocusState private var trying: Bool

    var body: some View {
        Form {
            if !settings.allowed { permission }
            Section {
                Picker("Flip what I just typed", selection: $settings.trigger) {
                    ForEach(Trigger.allCases, id: \.self) { Text($0.title) }
                }
                Toggle(isOn: $settings.automatic) {
                    Text("Fix as I type")
                    Text("Flips words by itself when it is sure.\nTo take a fix back, \(gesture) or press ⌘Z.")
                }
                if settings.automatic { exceptions }
            }
            if settings.allowed { tryIt }
            Section {
                Toggle("Open at login", isOn: $atLogin).onChange(of: atLogin) { _, on in setAtLogin(on) }
            } footer: {
                HStack {
                    Text("Hafuch \(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "")")
                    Spacer()
                    Link("GitHub", destination: URL(string: "https://github.com/GiladKingsley/hafuch")!)
                }
                .font(.footnote)
            }
        }
        .formStyle(.grouped)
        .frame(width: 440)
        .frame(maxHeight: 720)
        .fixedSize(horizontal: false, vertical: true)
    }

    /// The shortcut, as it reads in the middle of a sentence.
    private var gesture: String { settings.trigger.title.prefix(1).lowercased() + settings.trigger.title.dropFirst() }

    private var permission: some View {
        Section {
            HStack {
                Image(systemName: "hand.raised.fill").foregroundStyle(.orange).font(.title2)
                VStack(alignment: .leading) {
                    Text("Hafuch needs Accessibility access")
                    Text("macOS requires it to read and correct what you type. Nothing you type is saved or sent.").font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Button("Allow…", action: allow)
            }
        }
    }

    private var tryIt: some View {
        Section("Try it") {
            TextField("Try it", text: $sample, prompt: Text("Type in the wrong language" + (settings.automatic ? "" : ", then \(gesture)")), axis: .vertical)
                .labelsHidden().font(.title3).lineLimit(2...4).focused($trying)
                .onAppear { trying = true }
        }
    }

    private var exceptions: some View {
        let apps = settings.quietApps
        return DisclosureGroup(isExpanded: $listing) {
            ForEach(apps, id: \.id) { app in
                HStack {
                    icon(app.url)
                    Text(FileManager.default.displayName(atPath: app.url.path).replacingOccurrences(of: ".app", with: ""))
                    Spacer()
                    Button("Remove", systemImage: "minus.circle") { settings.setQuiet(app.id, false) }
                        .labelStyle(.iconOnly).buttonStyle(.borderless)
                }
            }
            Button("Add an app…", action: addApp).frame(maxWidth: .infinity, alignment: .leading)
        } label: {
            HStack(spacing: 4) {
                Text("Except in")
                Spacer()
                if !listing {
                    ForEach(apps.prefix(6), id: \.id) { icon($0.url) }
                    if apps.count > 6 { Text("+\(apps.count - 6)").foregroundStyle(.secondary) }
                }
            }
            .frame(minHeight: 20)
            .contentShape(.rect)
            .onTapGesture { withAnimation { listing.toggle() } }
        }
    }

    private func icon(_ app: URL) -> some View {
        Image(nsImage: NSWorkspace.shared.icon(forFile: app.path)).resizable().frame(width: 20, height: 20)
    }

    private func addApp() {
        let panel = NSOpenPanel()
        panel.directoryURL = URL(filePath: "/Applications")
        panel.allowedContentTypes = [.application]
        panel.prompt = "Add"
        if panel.runModal() == .OK, let id = panel.url.flatMap(Bundle.init)?.bundleIdentifier { settings.setQuiet(id, true) }
    }

    private func setAtLogin(_ on: Bool) {
        let service = SMAppService.mainApp
        guard on != (service.status == .enabled) else { return }
        do { try on ? service.register() : service.unregister() } catch { NSAlert(error: error).runModal() }
        if service.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
        atLogin = service.status == .enabled
    }
}
