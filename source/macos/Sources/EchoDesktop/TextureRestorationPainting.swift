import Foundation

struct TextureRestorationPainting: Codable, Equatable, Sendable {
    var alignmentArtifact: String
    var strokes: [TextureRestorationStroke] = []

    var isValid: Bool {
        !alignmentArtifact.isEmpty && strokes.allSatisfy(\.isValid)
    }

    var overlay: TexturePriorityPainting {
        TexturePriorityPainting(
            alignmentArtifact: alignmentArtifact,
            strokes: strokes.map { TexturePriorityStroke(weight: pow(4, $0.strength), samples: $0.samples) })
    }
}
