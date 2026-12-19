import Foundation

public struct DesktopProcessingStatus: Codable, Sendable {
    public let projectId: String
    public let jobId: String
    public let state: String
    public let stage: String
    public let message: String
    public let runId: String?

    public var isActive: Bool {
        ["queued", "running", "paused", "cancelling"].contains(state)
    }

    public func notificationTitle(for job: String, project: String) -> String? {
        guard projectId == project, jobId == job, !job.isEmpty else {
            return "The Mac no longer reports this run. Check saved results."
        }
        if isActive { return nil }
        switch state {
        case "completed": return "Reconstruction complete. The result is ready on your Mac."
        case "cancelled": return "The run was cancelled."
        case "failed": return "Processing failed. Check the run on your Mac."
        default: return "Processing status changed. Check the run on your Mac."
        }
    }
}
