import Foundation

struct CaptureGuidanceResult: Decodable {
    var candidateCount: Int? = nil
    var verifiedCount: Int? = nil
    var coveredCells: Int? = nil
    var analysisMilliseconds: Double? = nil
    let state: String
    let prompt: String
    let featureCount: Int
    let matchCount: Int
    let points: [CaptureGuidancePoint]
    var correspondences: [CaptureGuidanceCorrespondence] = []
    var warp: CaptureGuidanceWarp? = nil
    var lines: [CaptureGuidanceLine] = []
    var matchQuality = 0.0
}
