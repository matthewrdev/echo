import EchoJobs
import ServiceManagement
import SwiftUI

struct MonitorSettingsView: View {
    @State private var preferences: MonitorPreferences?
    @State private var busy = false
    @State private var failure: String?
    @Environment(\.scenePhase) private var phase

    var body: some View {
        Form {
            Section("Menu bar monitor") {
                Toggle("Open monitor at login", isOn: binding("login", preferences?.login))
                Toggle("Enable notifications", isOn: binding("notifications", preferences?.notifications))
                Text("Keep the monitor running to receive notifications when Echo is closed.")
                    .font(.caption).foregroundStyle(.secondary)
            }.disabled(busy || preferences == nil)
            if let preferences, preferences.notifications {
                Section("Alerts") {
                    ForEach(MonitorAlert.allCases, id: \.self) { alert in
                        Toggle(alert.label, isOn: binding(alert.rawValue, preferences.alerts[alert.rawValue]))
                    }
                }.disabled(busy)
                if preferences.permission != "allowed" {
                    Text(
                        preferences.permission == "unknown"
                            ? "Waiting for Echo Host to check notification permission…"
                            : "Check Echo Host in System Settings → Notifications. " + preferences.permission
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    Button("Check permission again") { update(["notifications", "on"]) }
                }
            }
            if preferences?.requiresApproval == true {
                Button("Review Login Items in System Settings") {
                    SMAppService.openSystemSettingsLoginItems()
                }
            }
            if let failure {
                Text(failure).foregroundStyle(.red).font(.caption)
                Button("Retry") { update() }
            }
        }
        .formStyle(.grouped)
        .onAppear { update() }
        .task(id: preferences?.notifications) {
            guard preferences?.notifications == true else { return }
            for _ in 0..<8 where preferences?.permission == "unknown" {
                do { try await Task.sleep(for: .seconds(3)) } catch { return }
                update()
            }
        }
        .onChange(of: phase) { _, phase in if phase == .active { update() } }
    }

    private func binding(_ key: String, _ value: Bool?) -> Binding<Bool> {
        Binding(get: { value ?? false }, set: { update([key, $0 ? "on" : "off"]) })
    }

    private func update(_ arguments: [String] = []) {
        guard !busy else { return }
        busy = true
        failure = nil
        Task {
            defer { busy = false }
            let executable = Bundle.main.bundleURL.appendingPathComponent(
                "Contents/Helpers/EchoMonitor.app/Contents/MacOS/EchoMonitor")
            do {
                let data = try await HostCommandClient(executable: executable).execute(["--settings"] + arguments)
                preferences = try JSONDecoder().decode(MonitorPreferences.self, from: data)
            } catch { failure = error.localizedDescription }
        }
    }
}
