import Foundation

/// Per-photograph vegetation, rock and sky probabilities saved by the semantic stage.
struct SemanticProbabilityMap: Decodable {
    let imageId: String
    let width: Int
    let height: Int
    let vegetation: [UInt8]
    let rock: [UInt8]
    let sky: [UInt8]

    var isValid: Bool {
        let size = width.multipliedReportingOverflow(by: height)
        return width > 0 && height > 0 && !size.overflow && vegetation.count == size.partialValue
            && rock.count == vegetation.count && sky.count == vegetation.count
    }

    /// Samples the cell under a normalised photograph position.
    func sample(u: Double, v: Double) -> SemanticSample? {
        guard isValid, u.isFinite, v.isFinite, u >= 0, v >= 0, u < 1, v < 1 else { return nil }
        let x = min(width - 1, Int(u * Double(width)))
        let y = min(height - 1, Int(v * Double(height)))
        let index = y * width + x
        return SemanticSample(
            vegetation: Double(vegetation[index]) / 255, rock: Double(rock[index]) / 255,
            sky: Double(sky[index]) / 255, cellX: x, cellY: y)
    }
}
