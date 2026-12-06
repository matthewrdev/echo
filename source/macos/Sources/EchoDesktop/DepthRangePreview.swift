import Foundation

struct DepthRangePreview: Decodable {
    let alignmentRunId: String?
    let unavailableReason: String?
    let isMetric: Bool
    let imageCount: Int
    let nearMinimum: Double?
    let nearMaximum: Double?
    let farMinimum: Double?
    let farMaximum: Double?
    let subjectDistanceLimit: Double?
    let subjectDistanceSource: String

    var unit: String { isMetric ? "m" : "scene units" }
    var overallRange: String? {
        guard let nearMinimum, let farMaximum else { return nil }
        return range(nearMinimum, farMaximum)
    }

    func range(_ minimum: Double, _ maximum: Double) -> String {
        "\(minimum.formatted(.number.precision(.fractionLength(1))))–\(maximum.formatted(.number.precision(.fractionLength(1)))) \(unit)"
    }
}
