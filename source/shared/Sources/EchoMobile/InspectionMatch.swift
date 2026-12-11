import Foundation

public struct InspectionMatch: Codable, Sendable {
    public let a: [Double]
    public let b: [Double]
    public let geometricInlier: Bool?
}
