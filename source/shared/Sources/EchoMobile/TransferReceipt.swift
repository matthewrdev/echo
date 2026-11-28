import Foundation

public struct TransferReceipt: Codable, Sendable {
    public let projectId: String
    public let imageId: String
    public let sha256: String
}
