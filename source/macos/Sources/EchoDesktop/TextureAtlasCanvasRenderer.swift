import AppKit
import EchoAtlas

final class TextureAtlasCanvasRenderer: CanvasRenderer {
    private let data: TextureAtlasPresentation
    private let mode: TextureAtlasViewMode
    private var cachedVisible = CGRect.null
    private var cachedResolution: CGFloat = 0
    private var cachedOverlay: CGImage?
    var identity: String { data.id.uuidString }
    var size: CGSize {
        CGSize(width: data.coverage.statistics.width, height: data.coverage.statistics.height)
    }

    init(data: TextureAtlasPresentation, mode: TextureAtlasViewMode) {
        self.data = data
        self.mode = mode
    }

    func draw(in context: CGContext, scale: CGFloat) {
        let image = (mode == .coverage || mode == .coverageUVs) ? data.coverage.image : data.image
        image.draw(
            in: CGRect(origin: .zero, size: size), from: .zero,
            operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        if mode == .semantics, let semantics = data.semantics {
            semantics.overlay.draw(
                in: CGRect(origin: .zero, size: size), from: .zero,
                operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        }
        guard mode == .uvs || mode == .coverageUVs else { return }
        context.saveGState()
        context.clip(to: CGRect(origin: .zero, size: size))
        let visible = context.boundingBoxOfClipPath.intersection(CGRect(origin: .zero, size: size))
        let resolution = max(0.001, abs(context.convertToDeviceSpace(CGSize(width: 1, height: 0)).width))
        if visible != cachedVisible || resolution != cachedResolution {
            cachedOverlay = TextureAtlasWireframeRaster.render(
                paths: data.triangles, visible: visible, pixelsPerUnit: resolution)
            cachedVisible = visible
            cachedResolution = resolution
        }
        if let overlay = cachedOverlay {
            context.interpolationQuality = .none
            NSImage(cgImage: overlay, size: visible.size).draw(
                in: visible, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        }
        context.restoreGState()
    }

    func select(at point: CGPoint, tolerance: CGFloat) {}
}
