import Foundation

struct ReceivedPhotos: Decodable, Sendable {
    let projectId: String
    let hashes: Set<String>
}
