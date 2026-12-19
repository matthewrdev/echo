import AppKit
import EchoJobs
import SwiftUI
import UserNotifications

@MainActor
final class MonitorModel: ObservableObject {
    @Published private(set) var jobs: [EchoHostJob] = []
    @Published private(set) var host: EchoHostStatus?
    @Published private(set) var busy = false
    @Published var error: String?
    @Published private(set) var icon = EchoMenuIcon.makeImage()
    private let workingFrames = (0..<12).map { EchoMenuIcon.makeImage(frame: $0) }
    private var animation: Task<Void, Never>?
    var working: Bool {
        host?.running == true && error == nil && jobs.contains { $0.state == "running" }
    }

    private let registry: HostJobRegistry
    private let client: HostCommandClient
    private let desktop: URL
    private var polling: Task<Void, Never>?
    private let notifications: MonitorNotifications

    init(client: HostCommandClient, registry: HostJobRegistry, desktop: URL, notifications: MonitorNotifications) {
        self.registry = registry
        self.notifications = notifications
        self.client = client
        self.desktop = desktop
    }

    func start() {
        guard polling == nil else { return }
        polling = Task {
            while !Task.isCancelled {
                await update()
                try? await Task.sleep(
                    for: .seconds(
                        jobs.contains { !$0.isFinished } || UserDefaults.standard.bool(forKey: "monitorNotifications")
                            ? 3 : 15))
            }
        }
    }

    func command(_ arguments: [String] = []) {
        Task { await update(arguments) }
    }

    private func updateActivity() {
        guard working else {
            if let animation {
                animation.cancel()
                self.animation = nil
                icon = EchoMenuIcon.makeImage()
            }
            return
        }
        guard animation == nil else { return }
        animation = Task { [weak self] in
            var frame = 0
            while !Task.isCancelled, let self {
                icon = workingFrames[frame]
                if NSWorkspace.shared.accessibilityDisplayShouldReduceMotion { return }
                frame = (frame + 1) % workingFrames.count
                try? await Task.sleep(for: .milliseconds(100))
            }
        }
    }

    private func update(_ arguments: [String] = []) async {
        guard !busy else { return }
        busy = true
        defer {
            busy = false
            updateActivity()
        }
        do {
            if !arguments.isEmpty { _ = try await client.execute(arguments) }
            let decoder = JSONDecoder()
            host = try decoder.decode(EchoHostStatus.self, from: await client.execute(["host", "status"]))
            let latest = try await registry.read()
            notifications.observe(
                jobs: latest, running: host?.running == true, intentionalStop: arguments == ["host", "stop"])
            if host?.running == false && latest.contains(where: { !$0.isFinished }) {
                host = try decoder.decode(EchoHostStatus.self, from: await client.execute(["host", "start"]))
            }
            jobs = latest.sorted { $0.submittedAt > $1.submittedAt }
            error = nil
        } catch {
            if arguments.isEmpty { notifications.disconnected() }
            self.error = error.localizedDescription
        }
    }

    func open(_ url: URL? = nil) {
        let configuration = NSWorkspace.OpenConfiguration()
        if let url {
            NSWorkspace.shared.open([url], withApplicationAt: desktop, configuration: configuration) { _, error in
                if let error { Task { @MainActor in self.error = error.localizedDescription } }
            }
        } else {
            NSWorkspace.shared.openApplication(at: desktop, configuration: configuration) { _, error in
                if let error { Task { @MainActor in self.error = error.localizedDescription } }
            }
        }
    }
}
