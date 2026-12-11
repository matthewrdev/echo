import Foundation

public struct QualitySurveyPoint: Codable, Identifiable, Sendable {
    public let id: String
    public let type: String
    public let status: String
    public let reprojectionPixels: Double?
    public let eastMetres: Double?
    public let northMetres: Double?
    public let upMetres: Double?
    public let usedAsControl: Bool
}
