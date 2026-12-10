import AppKit

/// Atlas overlay colouring every triangle by its semantic class, with each class's share of triangles.
struct TextureAtlasSemantics {
    let overlay: NSImage
    let fractions: [SemanticLabel: Double]
}
