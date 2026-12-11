import Foundation

public struct QualityReportSection: Sendable {
    public let title: String
    public let rows: [QualityReportRow]
    public let note: String
}
