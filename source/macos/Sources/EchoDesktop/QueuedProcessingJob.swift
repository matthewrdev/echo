import Foundation

struct QueuedProcessingJob: Codable, Identifiable {
    var id = UUID()
    let root: String
    let projectID: String
    let projectName: String
    let revision: Int
    let artifactID: String
    let target: String
    let settings: ProcessingSettings
    var status = "pending"
    var message = ""
    var runID: String?
    var hostID: String?
    var hosted: Bool { hostID != nil && ["queued", "running", "paused", "cancelling", "submitting"].contains(status) }
}
