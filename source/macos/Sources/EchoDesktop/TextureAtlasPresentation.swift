import AppKit

struct TextureAtlasPresentation {
    let id = UUID()
    let image: NSImage
    let coverage: TextureAtlasCoverage
    let triangles: [CGPath]
    var coverageIsSampled = false
    var semantics: TextureAtlasSemantics?
    var semanticSource: TextureAtlasSemanticSource?
}
