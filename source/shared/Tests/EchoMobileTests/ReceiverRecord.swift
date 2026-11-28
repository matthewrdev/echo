import Foundation

struct ReceiverRecord: Decodable {
    let projectId: String
    let projectName: String
    let token: String
    let certificateSha256: String
    let addresses: [String]
}
