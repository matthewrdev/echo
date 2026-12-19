import EchoRendering
import MetalKit

final class SplatMetalView: MTKView {
    private let renderer: SplatRenderer
    private let report: (String) -> Void
    private var camera = SplatCamera()
    private var drawing = false
    private var pending = false

    init(renderer: SplatRenderer, report: @escaping (String) -> Void) {
        self.renderer = renderer
        self.report = report
        super.init(frame: .zero, device: renderer.device)
        isPaused = true
        enableSetNeedsDisplay = true
        colorPixelFormat = .bgra8Unorm
        setAccessibilityLabel("Gaussian cloud")
    }

    required init(coder: NSCoder) { fatalError("This view is created programmatically.") }

    func reset(view: ModelRenderView) {
        camera = SplatCamera(view: view)
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard !drawing else {
            pending = true
            return
        }
        guard let drawable = currentDrawable else { return }
        drawing = true
        // Only one orientation is sorted at a time. Coalesce input while a large cloud is in flight.
        let pose = camera
        let engine = renderer
        Task { [weak self] in
            do {
                try await Task.detached(priority: .userInitiated) {
                    try engine.draw(camera: pose, target: drawable.texture, drawable: drawable)
                }.value
            } catch {
                self?.report(error.localizedDescription)
            }
            guard let self else { return }
            self.drawing = false
            if self.pending {
                self.pending = false
                self.needsDisplay = true
            }
        }
    }

    override func mouseDown(with event: NSEvent) {
        if event.clickCount == 2 { reset(view: .front) }
    }

    override func mouseDragged(with event: NSEvent) {
        if event.modifierFlags.contains(.shift) {
            camera.pan += SIMD2(
                Float(2 * event.deltaX / max(bounds.width, 1)), Float(-2 * event.deltaY / max(bounds.height, 1)))
        } else {
            camera.rotate(x: Float(-event.deltaX) * 0.009, y: Float(-event.deltaY) * 0.009)
        }
        needsDisplay = true
    }

    override func magnify(with event: NSEvent) {
        zoom(Float(event.magnification))
    }

    override func scrollWheel(with event: NSEvent) {
        zoom(Float(event.scrollingDeltaY) * (event.hasPreciseScrollingDeltas ? 0.012 : 0.12))
    }

    private func zoom(_ delta: Float) {
        camera.zoom = min(64, max(0.1, camera.zoom * exp(delta)))
        needsDisplay = true
    }
}
