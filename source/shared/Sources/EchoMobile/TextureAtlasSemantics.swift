import CoreGraphics
import Foundation

/// Atlas overlay colouring every triangle by its semantic class, with each class's share of triangles.
public struct TextureAtlasSemantics {
    public let overlay: CGImage
    public let fractions: [SemanticLabel: Double]
}
