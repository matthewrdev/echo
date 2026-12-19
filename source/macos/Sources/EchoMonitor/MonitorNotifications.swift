import EchoJobs
import UserNotifications

@MainActor
final class MonitorNotifications: NSObject, UNUserNotificationCenterDelegate {
    private lazy var center: UNUserNotificationCenter = {
        let instance = makeCenter()
        instance.delegate = self
        return instance
    }()
    private let makeCenter: () -> UNUserNotificationCenter
    private let defaults: UserDefaults
    private var tracker = MonitorAlertTracker()
    private var checking = false
    private var pending: [MonitorNotice] = []
    private var lastCheck: Date?

    init(makeCenter: @escaping () -> UNUserNotificationCenter, defaults: UserDefaults) {
        self.makeCenter = makeCenter
        self.defaults = defaults
        super.init()
    }

    func observe(jobs: [EchoHostJob], running: Bool, intentionalStop: Bool) {
        let active = jobs.filter { !$0.isFinished }
        var notices = tracker.connection(running: running, hasWork: !active.isEmpty, intentionalStop: intentionalStop)
        notices += tracker.update(jobs, now: Date())
        var volumes: [String: Int64] = [:]
        for directory in Set(active.map({ $0.projectURL.deletingLastPathComponent() })) {
            if let values = try? directory.resourceValues(forKeys: [.volumeURLKey, .volumeAvailableCapacityKey]),
                let path = values.volume?.path, let bytes = values.volumeAvailableCapacity
            {
                volumes[path == "/" ? "your startup disk" : path] = Int64(bytes)
            }
        }
        notices += tracker.diskSpace(volumes)
        deliver(notices)
    }

    func disconnected() {
        deliver(tracker.connection(running: false, hasWork: true))
    }

    private func deliver(_ notices: [MonitorNotice]) {
        let preferences = MonitorPreferences(login: false, requiresApproval: false, defaults: defaults)
        guard preferences.notifications else {
            pending.removeAll()
            lastCheck = nil
            return
        }
        pending += notices.filter { preferences.alerts[$0.kind.rawValue] == true }
        guard !checking, !pending.isEmpty || lastCheck.map({ Date().timeIntervalSince($0) >= 60 }) ?? true else {
            return
        }
        checking = true
        Task {
            defer { checking = false }
            lastCheck = Date()
            do {
                let settings = await center.notificationSettings()
                var authorized =
                    settings.authorizationStatus == .authorized || settings.authorizationStatus == .provisional
                if settings.authorizationStatus == .notDetermined {
                    authorized = try await center.requestAuthorization(options: [.alert])
                }
                defaults.set(authorized ? "allowed" : "denied", forKey: "monitorPermission")
                guard authorized else {
                    pending.removeAll()
                    return
                }
                while !pending.isEmpty {
                    let notice = pending.removeFirst()
                    let content = UNMutableNotificationContent()
                    content.title = notice.kind.label
                    content.body = notice.detail
                    try await center.add(
                        UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil))
                }
            } catch {
                defaults.set(error.localizedDescription, forKey: "monitorPermission")
                NSLog("Echo notification failed: %@", error.localizedDescription)
            }
        }
    }

    nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter, willPresent notification: UNNotification
    ) async -> UNNotificationPresentationOptions {
        [.banner, .list]
    }
}
