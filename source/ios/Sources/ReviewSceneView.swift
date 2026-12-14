import EchoMobile
import SceneKit
import SwiftUI

struct ReviewSceneView: UIViewRepresentable {
    let scene: SCNScene
    let angle: ReviewViewAngle
    let zoom: Int
    let reset: Int
    let onSelect: (String) -> Void
    var profiler: ModelRenderingProfiler?
    var display = ReviewDisplayOptions()
    var snapshotRequest = 0
    var onSnapshot: (UIImage) -> Void = { _ in }

    var measurement: SurfaceDistance?
    var onMeasurePoint: ((SCNVector3) -> Void)?
    var onCropDrag: ((String, SCNVector3) -> Void)?

    var heatmap: SCNGeometry?
    var onFace: ((Int?) -> Void)?

    func makeCoordinator() -> ReviewSceneController { ReviewSceneController(onSelect: onSelect) }

    func makeUIView(context: Context) -> SCNView {
        let view = ReviewSceneSurface()
        view.didResize = { [weak controller = context.coordinator] in controller?.updateFraming() }
        view.allowsCameraControl = false
        view.autoenablesDefaultLighting = true
        view.antialiasingMode = .multisampling4X
        context.coordinator.attach(view)
        view.accessibilityLabel =
            "3D review. Drag to orbit, use two fingers to pan, pinch to zoom, or tap a camera to select it."
        return view
    }

    func updateUIView(_ view: SCNView, context: Context) {
        view.delegate = profiler
        view.showsStatistics = profiler?.showStatistics ?? false
        view.rendersContinuously = (profiler?.recording ?? false) || (profiler?.showStatistics ?? false)
        context.coordinator.display(scene, angle: angle, zoom: zoom, reset: reset)
        context.coordinator.apply(display, heatmap: heatmap)
        context.coordinator.onFace = onFace
        context.coordinator.snapshot(snapshotRequest, completion: onSnapshot)
        context.coordinator.onSelect = onSelect
        context.coordinator.onCropDrag = onCropDrag
        context.coordinator.onMeasurePoint = onMeasurePoint
        context.coordinator.measurement = measurement
        view.accessibilityHint = measurement == nil ? nil : "Touch and hold the model to measure a distance."
    }
}
