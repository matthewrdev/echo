import CryptoKit
import Foundation

public struct DesktopOriginalPhoto: Codable, Identifiable, Sendable {
    public let id: String
    public let name: String
    public let sets: [String]
    public let sha256: String
    public let `extension`: String
    public let bytes: Int
    public let unavailableReason: String?

    public var available: Bool {
        unavailableReason == nil && bytes > 0 && bytes <= 40 * 1024 * 1024
            && ["jpg", "jpeg", "png", "heic", "heif"].contains(`extension`)
    }

    public func verify(_ data: Data) throws {
        guard available, data.count == bytes,
            SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == sha256
        else { throw MobileError("Photo verification failed. Refresh the Mac photo list and retry.") }
    }
}
