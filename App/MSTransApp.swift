import SwiftUI

@main
struct MSTransApp: App {
    init() {
        // `-printDiagnostics YES` prints the keyboard diagnostics at launch (used by CI).
        if UserDefaults.standard.bool(forKey: "printDiagnostics") {
            print(Diagnostics.report())
            fflush(stdout)
        }
    }

    var body: some Scene {
        WindowGroup { RootView() }
    }
}

enum AppTab: String, Hashable {
    case translate, conversation, history, glossary, settings
}

struct RootView: View {
    /// Launching with `-initialTab history` opens that tab (CI takes screenshots this way).
    @State private var tab = AppTab(rawValue: UserDefaults.standard.string(forKey: "initialTab") ?? "") ?? .translate
    /// MSTrans may be used on this iPhone (see `Access`): until then, the screen to ask the owner.
    @State private var allowed = Access.shared.active
    @State private var checking = false
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        Group {
            if allowed {
                tabs
            } else {
                AccessView { allowed = true }
            }
        }
        .task { check() }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active { check() }
        }
    }

    /// Whether the owner still allows this iPhone, asked each time the app comes to the front (at
    /// most once a minute): taken back, the app closes its tabs.
    private func check() {
        let access = Access.shared
        guard allowed, access.configured else { return }
        guard access.active else { return lock() }
        guard access.due(60), !checking else { return }
        checking = true
        Task {
            _ = await access.refresh()
            checking = false
            if !access.active { lock() }
        }
    }

    private func lock() {
        guard allowed else { return }
        NotificationCenter.default.post(name: .accessLost, object: nil)
        allowed = false
    }

    private var tabs: some View {
        TabView(selection: $tab) {
            TranslateView(showSettings: { tab = .settings }, showHistory: { tab = .history })
                .tabItem { Label("Dịch", systemImage: "translate") }
                .tag(AppTab.translate)
            ConversationView()
                .tabItem { Label("Hội thoại", systemImage: "person.2.wave.2.fill") }
                .tag(AppTab.conversation)
            HistoryView()
                .tabItem { Label("Lịch sử", systemImage: "clock.arrow.circlepath") }
                .tag(AppTab.history)
            GlossaryView()
                .tabItem { Label("Thuật ngữ", systemImage: "character.book.closed.fill") }
                .tag(AppTab.glossary)
            SettingsView()
                .tabItem { Label("Cài đặt", systemImage: "gearshape.fill") }
                .tag(AppTab.settings)
        }
        .tint(.brandGreen)
    }
}
