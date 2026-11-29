import Foundation

struct TextureRestorationStroke: Codable, Equatable, Sendable {
    var sourceImageId: String
    var strength: Double = 1
    var samples: [TextureBrushSample] = []

    var isValid: Bool {
        !sourceImageId.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            && strength.isFinite && strength > 0 && strength <= 1
            && !samples.isEmpty && samples.allSatisfy(\.isValid)
    }
}
