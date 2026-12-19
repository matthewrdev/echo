import AppKit
import EchoJobs
import ServiceManagement
import SwiftUI

@main
enum MonitorEntry {
    @MainActor
    static func main() async {
        guard CommandLine.arguments.dropFirst().first == "--settings" else {
            EchoMonitorApp.main()
            return
        }
        do {
            let preferences = try await configure(Array(CommandLine.arguments.dropFirst(2)))
            print(String(decoding: try JSONEncoder().encode(preferences), as: UTF8.self))
        } catch {
            FileHandle.standardError.write(Data((error.localizedDescription + "\n").utf8))
            exit(1)
        }
    }

    // Run in the monitor bundle so login registration and alerts keep their original app identity.
    @MainActor
    private static func configure(_ arguments: [String]) async throws -> MonitorPreferences {
        let service = SMAppService.mainApp
        let defaults = UserDefaults.standard
        if !arguments.isEmpty {
            guard arguments.count == 2,
                ["login", "notifications"].contains(arguments[0]) || MonitorAlert(rawValue: arguments[0]) != nil,
                ["on", "off"].contains(arguments[1])
            else {
                throw NSError(
                    domain: "EchoMonitor", code: 2,
                    userInfo: [NSLocalizedDescriptionKey: "Use echo monitor settings --help."])
            }
            let enabled = arguments[1] == "on"
            if arguments[0] == "login" {
                if enabled && service.status != .enabled && service.status != .requiresApproval {
                    try service.register()
                } else if !enabled && (service.status == .enabled || service.status == .requiresApproval) {
                    try await service.unregister()
                }
            } else {
                let key = arguments[0] == "notifications" ? "monitorNotifications" : "monitorAlert." + arguments[0]
                defaults.set(enabled, forKey: key)
                if enabled && defaults.bool(forKey: "monitorNotifications") {
                    let config = NSWorkspace.OpenConfiguration()
                    config.activates = false
                    _ = try await NSWorkspace.shared.openApplication(at: Bundle.main.bundleURL, configuration: config)
                }
            }
        }
        let status = service.status
        return MonitorPreferences(
            login: status == .enabled, requiresApproval: status == .requiresApproval,
            defaults: defaults)
    }
}
