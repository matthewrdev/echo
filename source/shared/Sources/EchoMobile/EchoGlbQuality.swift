import Foundation

public struct EchoGlbQuality: Codable, Sendable {
    public let selectedPhotographs: Int
    public let registeredPhotographs: Int
    public var triangleCount: Int?
    public let medianResidual: Double?
    public let residualUnit: String?
}
