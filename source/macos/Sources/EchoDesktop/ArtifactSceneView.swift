import EchoDensity
import EchoMobile
import EchoRendering
import SceneKit

final class ArtifactSceneView: SCNView {
    weak var measurement: SurfaceDistance?
    private var measurementPress: Task<Void, Never>?
    private var heldForMeasurement = false
    weak var densityHover: TexelDensityHover?
    let renderObserver = SceneViewportRenderer()
    let exclusionOverlay = ExclusionSceneOverlay()
    let cropHandles = CropHandleInteraction()
    let cropBrush = CropBrushInteraction()
    let textureBrush = TextureBrushInteraction()
    private var brushTracking: NSTrackingArea?
    var selectSurfacePoint: ((SCNVector3) -> Void)?
    var placeExclusion: ((SCNVector3) -> Void)?
    var artifactIdentity = ""
    var artifactTitle = ""
    var artifactDetail = ""
    var showBackFaces = true {
        didSet { MeshFaceVisibility().apply(to: scene, showBackFaces: showBackFaces) }
    }
    var artifactMetricScale = false
    var needsInitialFit = true
    var inspection: SparseInspectionData?
    var cameraInspection: CameraInspectionData?
    weak var restorationModel: TextureRestorationEditorModel?
    private var restorationHoverTime = 0.0
    var selection: ((SparseSelection?) -> Void)?
    private let cloudHighlight = CloudCameraHighlight()
    private let artifactOrbit = ArtifactOrbitInteraction()
    private let toolCamera = ToolCameraInteraction()
    private var pointerInteraction = ScenePointerInteraction.idle
    private var pointerLocation = NSPoint.zero
    private var optionHeld = false
    private var hasBrush: Bool {
        cropBrush.configuration != nil || textureBrush.configuration != nil || restorationModel != nil
    }

    private var cameraOverride: Bool {
        // Brushes require Option. Other tools, such as crop handles, use Option to bypass editing.
        hasBrush ? !optionHeld : optionHeld
    }

    private var mouseStart: NSPoint?
    private var highlighted: SparseSelection?
    private weak var highlightedScene: SCNScene?
    private var cameraMarker: SCNNode?
    private var selectionOverlay: SCNNode?

    override func scrollWheel(with event: NSEvent) {
        cancelMeasurementPress()
        densityHover?.clear()
        if !cropBrush.active { super.scrollWheel(with: event) }
    }

    override func magnify(with event: NSEvent) {
        cancelMeasurementPress()
        if !cropBrush.active { super.magnify(with: event) }
    }

    override func rotate(with event: NSEvent) {
        // Consume trackpad twist gestures so SceneKit cannot roll the viewing camera.
    }

    override func layout() {
        super.layout()
        if needsInitialFit, bounds.width > 1, bounds.height > 1, scene != nil {
            fitArtifact()
        }
    }

    func fitArtifact(direction: SceneViewDirection? = nil) {
        guard let scene, let camera = pointOfView else { return }
        guard let artifact = scene.rootNode.childNode(withName: "artifact", recursively: false) else { return }
        let box = artifact.boundingBox
        let fit = SceneBounds(positions: [
            [box.min.x, box.min.y, box.min.z], [box.max.x, box.max.y, box.max.z],
        ])
        defaultCameraController.stopInertia()
        if let direction {
            fit.fit(camera: camera, size: bounds.size, direction: direction)
        } else {
            let front = camera.worldFront
            fit.fit(
                camera: camera, size: bounds.size,
                offset: SCNVector3(-front.x, -front.y, -front.z), up: camera.worldUp)
        }
        defaultCameraController.target = fit.centre
        needsInitialFit = false
    }

    func cancelMeasurementPress() {
        measurementPress?.cancel()
        measurementPress = nil
    }

    private func scheduleMeasurement(at point: NSPoint) {
        guard let measurement else { return }
        measurementPress = Task { @MainActor [weak self, weak measurement] in
            do { try await Task.sleep(for: .milliseconds(500)) } catch { return }
            guard let self, let measurement, self.measurement === measurement,
                self.mouseStart != nil, self.window != nil
            else { return }
            self.heldForMeasurement = measurement.pick(
                at: point, in: self, artifactName: "artifact", starting: true, backFaces: self.showBackFaces)
        }
    }

    override func mouseDown(with event: NSEvent) {
        cancelMeasurementPress()
        heldForMeasurement = false
        densityHover?.clear()
        window?.makeFirstResponder(self)
        let location = convert(event.locationInWindow, from: nil)
        updateModifiers(event.modifierFlags)
        pointerLocation = location
        mouseStart = nil
        if cameraOverride {
            pointerInteraction = .toolCamera
            toolCamera.begin(at: location, modifiers: event.modifierFlags, in: self)
            return
        }
        updateRestorationCameras(at: location)
        if let restorationModel {
            // Resolve the source before the first stamp, including clicks without a preceding hover.
            textureBrush.configuration = restorationModel.brush
            guard textureBrush.configuration != nil else { return }
            restorationModel.beginStroke()
        }
        if cropBrush.begin(at: location, in: self) || cropHandles.begin(at: location, in: self)
            || textureBrush.begin(at: location, in: self)
        {
            pointerInteraction = .tool
            return
        }
        mouseStart = location
        let nativePan =
            event.modifierFlags.contains(.shift) || event.modifierFlags.contains(.control)
            || event.modifierFlags.contains(.command)
        if !nativePan { scheduleMeasurement(at: location) }
        if !nativePan, artifactOrbit.begin(at: location, in: self) {
            pointerInteraction = .artifactOrbit
            return
        }
        pointerInteraction = .nativeCamera
        super.mouseDown(with: event)
    }

    override func mouseDragged(with event: NSEvent) {
        updateModifiers(event.modifierFlags)
        pointerLocation = convert(event.locationInWindow, from: nil)
        if heldForMeasurement { return }
        if let start = mouseStart, hypot(pointerLocation.x - start.x, pointerLocation.y - start.y) >= 4 {
            cancelMeasurementPress()
            mouseStart = nil
        }
        switch pointerInteraction {
        case .tool:
            if !cropBrush.drag(to: pointerLocation, in: self), !cropHandles.move(to: pointerLocation, in: self) {
                _ = textureBrush.drag(to: pointerLocation, in: self)
            }
        case .toolCamera:
            toolCamera.drag(to: pointerLocation, in: self)
        case .artifactOrbit:
            artifactOrbit.drag(to: pointerLocation, in: self)
        case .nativeCamera:
            super.mouseDragged(with: event)
        case .idle, .finished:
            break
        }
    }

    override func flagsChanged(with event: NSEvent) {
        updateModifiers(event.modifierFlags)
        super.flagsChanged(with: event)
    }

    private func updateModifiers(_ modifiers: NSEvent.ModifierFlags) {
        let held = modifiers.contains(.option)
        guard held != optionHeld else { return }
        optionHeld = held
        if cameraOverride {
            mouseStart = nil
            if pointerInteraction == .artifactOrbit { artifactOrbit.end(in: self) }
            if pointerInteraction == .tool || pointerInteraction == .finished || pointerInteraction == .artifactOrbit {
                if pointerInteraction == .tool { finishTool(at: pointerLocation) }
                pointerInteraction = .toolCamera
                toolCamera.begin(at: pointerLocation, modifiers: modifiers, in: self)
            }
        } else if pointerInteraction == .toolCamera {
            toolCamera.end(at: pointerLocation, in: self)
            // Require a fresh click before editing so a camera drag never leaves a mark.
            pointerInteraction = .finished
        }
        updatePointerCursor()
    }

    private func finishTool(at location: NSPoint) {
        if !cropBrush.end(in: self), !cropHandles.end(at: location, in: self) {
            _ = textureBrush.end(in: self)
        }
        restorationModel?.endStroke()
    }

    private func updatePointerCursor() {
        guard bounds.contains(pointerLocation) else { return }
        if cameraOverride {
            toolTip = nil
            textureBrush.hideCursor()
            cropBrush.hideCursor()
            if pointerInteraction == .toolCamera { NSCursor.closedHand.set() } else { NSCursor.openHand.set() }
        } else {
            cropHandles.hover(at: pointerLocation, in: self)
            textureBrush.moveCursor(to: pointerLocation, in: self)
            cropBrush.moveCursor(to: pointerLocation, in: self)
        }
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let brushTracking { removeTrackingArea(brushTracking) }
        let tracking = NSTrackingArea(
            rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeInKeyWindow, .inVisibleRect], owner: self
        )
        addTrackingArea(tracking)
        brushTracking = tracking
    }

    override func mouseMoved(with event: NSEvent) {
        updateModifiers(event.modifierFlags)
        pointerLocation = convert(event.locationInWindow, from: nil)
        densityHover?.update(in: self, at: pointerLocation)
        if event.timestamp - restorationHoverTime >= 0.1 {
            restorationHoverTime = event.timestamp
            updateRestorationCameras(at: pointerLocation)
        }
        updatePointerCursor()
        super.mouseMoved(with: event)
    }

    override func mouseEntered(with event: NSEvent) {
        updateModifiers(event.modifierFlags)
        pointerLocation = convert(event.locationInWindow, from: nil)
        updatePointerCursor()
        super.mouseEntered(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        cancelMeasurementPress()
        densityHover?.clear()
        pointerLocation = convert(event.locationInWindow, from: nil)
        toolTip = nil
        textureBrush.hideCursor()
        cropBrush.hideCursor()
        super.mouseExited(with: event)
    }

    override func mouseUp(with event: NSEvent) {
        cancelMeasurementPress()
        updateModifiers(event.modifierFlags)
        let location = convert(event.locationInWindow, from: nil)
        pointerLocation = location
        let interaction = pointerInteraction
        pointerInteraction = .idle
        defer {
            mouseStart = nil
            updatePointerCursor()
        }
        switch interaction {
        case .tool:
            finishTool(at: location)
            return
        case .toolCamera:
            toolCamera.end(at: location, in: self)
            return
        case .idle, .finished:
            return
        case .artifactOrbit:
            artifactOrbit.end(in: self)
        case .nativeCamera:
            super.mouseUp(with: event)
        }
        guard !heldForMeasurement, let start = mouseStart, hypot(location.x - start.x, location.y - start.y) < 4
        else { return }
        if let selectSurfacePoint {
            if let point = exclusionPoint(at: location) { selectSurfacePoint(point) }
            return
        }
        if let placeExclusion {
            if let point = exclusionPoint(at: location) {
                placeExclusion(point)
            }
            return
        }
        if let measurement, measurement.awaitingEnd,
            event.modifierFlags.intersection([.shift, .control, .command, .option]).isEmpty
        {
            measurement.pick(
                at: location, in: self, artifactName: "artifact", starting: false, backFaces: showBackFaces)
            return
        }
        guard selection != nil else { return }
        if let cameraInspection {
            selection?(pick(at: location, cameras: cameraInspection.cameras, tracks: []))
        } else if let inspection {
            selection?(pick(at: location, inspection: inspection))
        }
    }

    func exclusionPoint(at location: NSPoint) -> SCNVector3? {
        guard let artifact = scene?.rootNode.childNode(withName: "artifact", recursively: false) else { return nil }
        if artifact.geometry?.elements.first?.primitiveType == .point {
            return CloudPointPicker().pick(at: location, in: self, node: artifact)
        }
        return hitTest(location, options: [.rootNode: artifact, .backFaceCulling: !showBackFaces]).first?
            .worldCoordinates
    }

    func updateRestorationCameras(at location: NSPoint) {
        guard let restorationModel, !restorationModel.strokeActive,
            let data = cameraInspection,
            let artifact = scene?.rootNode.childNode(withName: "artifact", recursively: false),
            let point = exclusionPoint(at: location)
        else { return }
        restorationModel.updateCameras(RestorationCameraVisibility().cameras(at: point, data: data, artifact: artifact))
        textureBrush.configuration = restorationModel.brush
    }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53, let measurement, measurement.start != nil {
            measurement.clear()
            return
        }
        if !handleCameraKey(event) { super.keyDown(with: event) }
    }

    func handleCameraKey(_ event: NSEvent) -> Bool {
        if event.keyCode == 53, cropBrush.cancel(in: self) { return true }
        if event.keyCode == 53, cropHandles.cancel(in: self) { return true }
        if event.keyCode == 53, textureBrush.cancel(in: self) {
            restorationModel?.endStroke()
            return true
        }
        if event.keyCode == 53, highlighted != nil {
            selection?(nil)
            highlight(nil)
            return true
        }
        return moveCamera(with: event)
    }

    func moveCamera(with event: NSEvent) -> Bool {
        guard event.modifierFlags.intersection([.command, .control, .option, .shift]).isEmpty,
            event.keyCode == 123 || event.keyCode == 124
        else { return false }
        if let restorationModel {
            restorationModel.moveCamera(by: event.keyCode == 123 ? -1 : 1)
            return true
        }
        return moveCamera(by: event.keyCode == 123 ? -1 : 1)
    }

    @discardableResult
    func moveCamera(by offset: Int) -> Bool {
        guard case .camera(let imageID) = highlighted, let selection else { return false }
        let cameras = cameraInspection?.cameraOrder ?? inspection?.cameraOrder ?? []
        guard let index = cameras.firstIndex(of: imageID) else { return false }
        let nextIndex = min(max(0, index + offset), cameras.count - 1)
        if nextIndex != index {
            let next = SparseSelection.camera(cameras[nextIndex])
            selection(next)
            highlight(next)
        }
        return true
    }

    func pick(at location: NSPoint, inspection: SparseInspectionData) -> SparseSelection? {
        pick(
            at: location, cameras: inspection.cameras, tracks: inspection.tracks,
            visibleTrackIndices: inspection.visibleTrackIndices)
    }

    func pick(
        at location: NSPoint, cameras: [String: CameraPose], tracks: [SparseTrack], visibleTrackIndices: Set<Int>? = nil
    ) -> SparseSelection? {
        var nearest: SparseSelection?
        var distance = 12.0
        var nearestDepth = Double.infinity
        for camera in cameras.values.sorted(by: { $0.imageId < $1.imageId }) {
            let p = camera.centre
            let projected = projectPoint(SCNVector3(p[0], p[1], p[2]))
            guard projected.z >= 0, projected.z <= 1 else { continue }
            let dy = (isFlipped ? bounds.height - projected.y : projected.y) - location.y
            let candidate = hypot(projected.x - location.x, dy)
            if candidate < distance || (abs(candidate - distance) < 0.1 && projected.z < nearestDepth) {
                nearest = .camera(camera.imageId)
                distance = candidate
                nearestDepth = projected.z
            }
        }
        for (index, track) in tracks.enumerated() where visibleTrackIndices?.contains(index) ?? true {
            let p = track.position
            let projected = projectPoint(SCNVector3(p[0], p[1], p[2]))
            guard projected.z >= 0, projected.z <= 1 else { continue }
            let dy = (isFlipped ? bounds.height - projected.y : projected.y) - location.y
            let candidate = hypot(projected.x - location.x, dy)
            if candidate < distance || (abs(candidate - distance) < 0.1 && projected.z < nearestDepth) {
                nearest = .point(index)
                distance = candidate
                nearestDepth = projected.z
            }
        }
        return nearest
    }

    func highlight(_ selected: SparseSelection?) {
        guard highlighted != selected || highlightedScene !== scene else { return }
        SCNTransaction.begin()
        SCNTransaction.disableActions = true
        defer { SCNTransaction.commit() }
        highlighted = selected
        highlightedScene = scene
        selectionOverlay?.removeFromParentNode()
        selectionOverlay = nil
        scene?.rootNode.childNode(withName: "artifact", recursively: false)?.opacity = 1
        if case .camera(let imageID) = selected,
            let frustum = cameraInspection?.frustums[imageID] ?? inspection?.frustums[imageID], let scene
        {
            let artifact = scene.rootNode.childNode(withName: "artifact", recursively: false)
            if let artifact, artifact.geometry?.elements.first?.primitiveType == .point {
                cloudHighlight.show(frustum, on: artifact)
            } else {
                cloudHighlight.clear()
            }
            if cameraMarker?.parent !== scene.rootNode {
                cameraMarker?.removeFromParentNode()
                let marker = markers([SCNVector3Zero], color: .systemYellow, radius: 8)
                marker.name = "sparse-selection"
                marker.addChildNode(CameraFrustumDisplay().makeSelectedNode())
                scene.rootNode.addChildNode(marker)
                cameraMarker = marker
            }
            // Repeated arrow keys move one retained marker instead of churning the live node hierarchy.
            cameraMarker?.position = SCNVector3(frustum.centre.x, frustum.centre.y, frustum.centre.z)
            if let node = cameraMarker?.childNode(withName: "selected-camera-frustum", recursively: false) {
                CameraFrustumDisplay().update(node, frustum: frustum, artifact: artifact)
            }
            return
        }
        cameraMarker?.removeFromParentNode()
        cameraMarker = nil
        cloudHighlight.clear()
        guard let selected, let inspection, let scene else { return }
        switch selected {
        case .point(let index):
            guard inspection.tracks.indices.contains(index) else { return }
            highlight(track: inspection.tracks[index], inspection: inspection, scene: scene)
        case .camera(let imageID):
            guard let camera = inspection.cameras[imageID] else { return }
            let node = SCNNode()
            node.name = "sparse-selection"
            let positions = (inspection.cameraTracks[imageID] ?? []).map { index in
                let p = inspection.tracks[index].position
                return SCNVector3(p[0], p[1], p[2])
            }
            node.addChildNode(markers(positions, color: .systemYellow, radius: 4))
            node.addChildNode(
                markers(
                    [SCNVector3(camera.centre[0], camera.centre[1], camera.centre[2])], color: .systemOrange, radius: 8)
            )
            scene.rootNode.childNode(withName: "artifact", recursively: false)?.opacity = 0.15
            scene.rootNode.addChildNode(node)
            selectionOverlay = node
        }
    }

    private func highlight(track: SparseTrack, inspection: SparseInspectionData, scene: SCNScene) {
        let p = SCNVector3(track.position[0], track.position[1], track.position[2])
        let node = SCNNode()
        node.name = "sparse-selection"
        var rays: [SCNVector3] = []
        for observation in track.observations {
            if let camera = inspection.cameras[observation.imageID] {
                rays += [p, SCNVector3(camera.centre[0], camera.centre[1], camera.centre[2])]
            }
        }
        let lines = SCNGeometry(
            sources: [SCNGeometrySource(vertices: rays)],
            elements: [
                SCNGeometryElement(indices: Array(0..<UInt32(rays.count)), primitiveType: .line)
            ])
        lines.firstMaterial?.diffuse.contents = NSColor.systemYellow
        lines.firstMaterial?.lightingModel = .constant
        node.addChildNode(SCNNode(geometry: lines))
        node.addChildNode(markers([p], color: .systemOrange, radius: 8))
        scene.rootNode.addChildNode(node)
        selectionOverlay = node
    }

    private func markers(_ positions: [SCNVector3], color: NSColor, radius: CGFloat) -> SCNNode {
        let dots = SCNGeometryElement(
            data: nil, primitiveType: .point, primitiveCount: positions.count, bytesPerIndex: 0)
        dots.minimumPointScreenSpaceRadius = radius
        dots.maximumPointScreenSpaceRadius = radius
        let geometry = SCNGeometry(sources: [SCNGeometrySource(vertices: positions)], elements: [dots])
        geometry.firstMaterial?.diffuse.contents = color
        geometry.firstMaterial?.lightingModel = .constant
        geometry.firstMaterial?.readsFromDepthBuffer = false
        let node = SCNNode(geometry: geometry)
        node.renderingOrder = 10
        return node
    }
}
