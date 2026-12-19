import EchoMobile
import SwiftUI
import UserNotifications

@MainActor
final class ProcessingNotifications: NSObject, ObservableObject, UNUserNotificationCenterDelegate {
    private let center: UNUserNotificationCenter
    private let client: DesktopReviewClient
    private var delivered: Set<String> = []
    @Published private var jobs: [String: Task<Void, Never>] = [:]

    init(center: UNUserNotificationCenter, client: DesktopReviewClient) {
        self.center = center
        self.client = client
        super.init()
        center.delegate = self
    }

    func watching(_ job: String) -> Bool { jobs[job] != nil }

    func handlesCompletion(_ job: String) -> Bool { watching(job) || delivered.contains(job) }

    func stop(_ job: String) {
        jobs.removeValue(forKey: job)?.cancel()
    }

    func watch(_ job: String, pairing: DesktopPairing) async throws {
        guard try await center.requestAuthorization(options: [.alert, .sound]) else {
            throw MobileError("Allow notifications for Echo in Settings to receive Mac run alerts.")
        }
        guard !job.isEmpty, !watching(job) else { return }
        jobs[job] = Task { [weak self, client] in
            var failures = 0
            while !Task.isCancelled {
                do {
                    let status = try await client.processing(pairing: pairing, method: "GET", jobID: nil)
                    guard !Task.isCancelled else { return }
                    failures = 0
                    if let title = status.notificationTitle(for: job, project: pairing.projectId) {
                        self?.finish(job, title: title)
                        return
                    }
                } catch {
                    guard !Task.isCancelled else { return }
                    failures += 1
                    if failures >= 12 {
                        self?.finish(job, title: "Mac disconnected. Reopen processing to check the result.")
                        return
                    }
                }
                do { try await Task.sleep(for: .seconds(5)) } catch { return }
            }
        }
    }

    private func finish(_ job: String, title: String) {
        jobs[job] = nil
        delivered.insert(job)
        let content = UNMutableNotificationContent()
        content.title = "Echo · Mac processing"
        content.body = title
        content.sound = .default
        center.add(
            UNNotificationRequest(identifier: "echo-processing-" + job, content: content, trigger: nil),
            withCompletionHandler: nil)
    }

    nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter, willPresent notification: UNNotification
    ) async -> UNNotificationPresentationOptions {
        [.banner, .sound, .list]
    }
}
