import Foundation

public struct DesktopCamera: Codable, Identifiable, Sendable {
    public let imageId: String
    public let centre: [Double]
    public let rotation: [Double]
    public let focalPixels: Double?
    public let source: String?
    public var id: String { imageId }
}
