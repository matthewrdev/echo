import Foundation

struct ProcessingActivity: Identifiable, Codable {
    let id: UUID
    let date: Date
    let stage: String
    let message: String
}
