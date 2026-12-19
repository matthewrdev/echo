public enum MonitorAlert: String, CaseIterable, Codable, Sendable {
    case started, completed, failed, cancelled, stalled
    case queueCompleted = "queue-completed"
    case disconnected
    case lowDisk = "low-disk"

    public var label: String {
        switch self {
        case .started: return "Processing started"
        case .completed: return "Processing completed"
        case .failed: return "Processing failed"
        case .cancelled: return "Processing cancelled"
        case .stalled: return "No progress for 10 minutes"
        case .queueCompleted: return "Queue finished"
        case .disconnected: return "Host disconnected"
        case .lowDisk: return "Less than 10 GB free"
        }
    }
}
