import Foundation

/// Semantic evidence under the pointer, with the label Echo's reconstruction would act on.
struct SemanticSample: Equatable {
    let vegetation: Double
    let rock: Double
    let sky: Double
    let cellX: Int
    let cellY: Int

    var other: Double { max(0, 1 - vegetation - rock - sky) }

    /// Matches the photograph thresholds used for vegetation optimisation; anything weaker
    /// is shown as unknown rather than forced into a class.
    var label: SemanticLabel {
        if sky >= 0.8 { return .sky }
        if vegetation >= 0.75 && rock < 0.2 { return .vegetation }
        if rock >= 0.6 { return .rock }
        if vegetation >= 0.5 { return .mixed }
        return .unknown
    }

    var confidence: Double {
        switch label {
        case .sky: return sky
        case .vegetation: return vegetation
        case .rock: return rock
        case .mixed: return vegetation
        case .unknown: return max(vegetation, rock, sky, other)
        }
    }
}
