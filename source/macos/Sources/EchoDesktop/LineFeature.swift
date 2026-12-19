import Foundation

struct LineFeature {
    let start: [Double]
    let end: [Double]
    let strength: Double
    let descriptor: FeatureDescriptorSlice

    var midpoint: [Double] { [(start[0] + end[0]) / 2, (start[1] + end[1]) / 2] }
    var length: Double { hypot(end[0] - start[0], end[1] - start[1]) }
}
