import Foundation

struct DroneImportProgress: Sendable {
    let stage: String
    var detail = ""
    var fraction: Double?
}
