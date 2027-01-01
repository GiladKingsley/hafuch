import ServiceManagement
import SwiftUI
import UniformTypeIdentifiers

/// The settings window.
struct SettingsView: View {
    @Bindable var settings: Settings
    let allow: () -> Void
    @State private var atLogin = SMAppService.mainApp.status == .enabled
    @State private var sample = ""
    @State private var onRight = false
    @State private var listing = false
    @FocusState private var trying: Bool

    var body: some View {
        Form {
            if !settings.allowed { permission }
            Section {
                shortcut
                Toggle(isOn: $settings.automatic) {
                    Text("Fix as I type")
                    Text("Flips words by itself when it is sure.\nTo take a fix back, \(settings.trigger.gesture) or \(settings.trigger.own == nil ? "press " : "")⌘Z.")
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

    @ViewBuilder private var shortcut: some View {
        if settings.picking {
            LabeledContent {
                Text("Press the keys…")
            } label: {
                Text("Flipping shortcut")
                Text("An F key (with fn on a laptop), or ⌘ or ⌃ with a letter or digit. Esc cancels.")
            }
        } else {
            // Nil stands for keys still to be picked.
            Picker(selection: Binding<Trigger?> { settings.trigger } set: { if let trigger = $0 { settings.trigger = trigger } else { settings.picking = true } }) {
                ForEach(Trigger.taps + (settings.trigger.own == nil ? [] : [settings.trigger]), id: \.self) { Text($0.title).tag($0 as Trigger?) }
                Divider()
                Text("Other keys…").tag(nil as Trigger?)
            } label: {
                Text("Flipping shortcut")
                if settings.stickyKeys, settings.trigger.own == nil {
                    Text("Sticky Keys is on, so tapping keys like Shift is for macOS. Choose “Other keys…” and press one, such as F8.")
                }
            }
        }
    }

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
            TextField("Try it", text: $sample, prompt: Text("Type in the wrong language" + (settings.automatic ? "" : ", then \(settings.trigger.gesture)")), axis: .vertical)
                .labelsHidden().font(.title3).lineLimit(2...4).focused($trying)
                // Hebrew goes on the right. Aligning the box itself would end the typing, so until then this is up to what macOS puts over it to type in.
                .multilineTextAlignment(onRight ? .trailing : .leading)
                .onChange(of: trying) { _, now in if !now { onRight = isHebrew(sample) } }
                .onReceive(NotificationCenter.default.publisher(for: NSText.didChangeNotification)) {
                    if let typing = $0.object as? NSTextView { typing.alignment = isHebrew(typing.string) ? .right : .left }
                }
                .onAppear { trying = true }
        }
    }

    private func isHebrew(_ text: String) -> Bool { text.first(where: \.isLetter).map(Layouts.isHebrew) ?? false }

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
