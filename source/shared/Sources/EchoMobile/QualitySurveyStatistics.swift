import Foundation

public struct QualitySurveyStatistics: Codable, Sendable {
    public let reference: String
    public let points: [QualitySurveyPoint]
    public let checkHorizontalRmseMetres: Double?
    public let checkVerticalRmseMetres: Double?
}
