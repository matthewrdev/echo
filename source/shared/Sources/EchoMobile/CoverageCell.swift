import Foundation

public struct CoverageCell: Identifiable, Sendable {
    public let id: Int
    public let minimumX: Double
    public let minimumZ: Double
    public let sizeX: Double
    public let sizeZ: Double
    public let value: Double
}
