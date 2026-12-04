import AppKit
import EchoRendering
import SceneKit

@MainActor
final class EchoViewerDiagnostics {
    private let application: NSApplication
    private let workspace: WorkspaceViewModel
    private let defaults: UserDefaults

    init(application: NSApplication, workspace: WorkspaceViewModel, defaults: UserDefaults) {
        self.application = application
        self.workspace = workspace
        self.defaults = defaults
    }

    func state() -> [String: Any] {
        let viewers = application.windows.filter(\.isVisible).flatMap { window in
            views(in: window.contentView).map { view -> [String: Any] in
                var result = camera(view)
                result["window"] = window.windowNumber
                result["windowTitle"] = window.title
                result["model"] = view.artifactIdentity
                result["title"] = view.artifactTitle
                result["detail"] = view.artifactDetail
                result["showBackFaces"] = view.showBackFaces
                result["metricScale"] = view.artifactMetricScale
                result["sourceCameraCount"] = view.cameraInspection?.cameras.count ?? 0
                result["width"] = view.bounds.width
                result["height"] = view.bounds.height
                result["triangles"] = meshParts(view).reduce(0) { total, part in
                    total + part.elements.filter { $0.primitiveType == .triangles }.reduce(0) { $0 + $1.primitiveCount }
                }
                return result
            }
        }
        return [
            "viewers": viewers, "project": workspace.root,
            "displayedRun": workspace.displayedRun?.id ?? "",
            "workingRun": workspace.workingRun?.id ?? "",
            "runStatus": workspace.workingRun?.status ?? workspace.displayedRun?.status ?? "none",
            "artifacts": workspace.displayedRun?.artifacts ?? [:],
        ]
    }

    func viewer(_ arguments: [String: String]) throws -> ArtifactSceneView {
        if let requested = arguments["window"] {
            guard let number = Int(requested),
                let window = application.windows.first(where: { $0.windowNumber == number && $0.isVisible }),
                let view = views(in: window.contentView).first
            else {
                throw failure("The requested viewer window is not open. Call echo.viewer_state.")
            }
            return view
        }
        if let window = application.keyWindow, let view = views(in: window.contentView).first { return view }
        let candidates = application.windows.filter(\.isVisible).flatMap { views(in: $0.contentView) }
        guard candidates.count == 1, let view = candidates.first else {
            throw failure("Specify a window from echo.viewer_state when no viewer or multiple viewers are active.")
        }
        return view
    }

    func camera(_ view: ArtifactSceneView) -> [String: Any] {
        guard let node = view.pointOfView else { return [:] }
        let m = node.simdWorldTransform
        return [
            "position": vector(node.worldPosition), "target": vector(view.defaultCameraController.target),
            "transform": (0..<4).flatMap { c in (0..<4).map { r in Double(m[c][r]) } },
            "fieldOfView": node.camera?.fieldOfView ?? 0,
            "orthographic": node.camera?.usesOrthographicProjection ?? false,
            "orthographicScale": node.camera?.orthographicScale ?? 0,
        ]
    }

    func setCamera(_ arguments: [String: String]) throws -> [String: Any] {
        let view = try viewer(arguments)
        guard let node = view.pointOfView else { throw failure("No camera is loaded.") }
        let action = arguments["action"] ?? "fit"
        if action == "fit" {
            view.fitArtifact()
        } else if action == "north" {
            view.fitArtifact(direction: .north)
        } else if action == "east" {
            view.fitArtifact(direction: .east)
        } else if action == "top" {
            view.fitArtifact(direction: .top)
        } else if action == "lookAt" {
            let position = try vectorArgument(arguments["position"])
            let target = try vectorArgument(arguments["target"])
            guard simd_distance(position, target) > 0.0001 else { throw failure("Position and target must differ.") }
            view.defaultCameraController.stopInertia()
            node.simdWorldPosition = position
            let offset = simd_normalize(position - target)
            let up = abs(offset.y) > 0.999 ? SCNVector3(0, 0, -1) : SCNVector3(0, 1, 0)
            node.look(at: SCNVector3(target), up: up, localFront: SCNVector3(0, 0, -1))
            view.defaultCameraController.target = SCNVector3(target)
            view.needsInitialFit = false
        } else {
            throw failure("action must be fit, north, east, top or lookAt.")
        }
        return camera(view)
    }

    func display(_ arguments: [String: String]) throws -> [String: Any] {
        let view = try viewer(arguments)
        guard let value = arguments["showBackFaces"], value == "true" || value == "false" else {
            throw failure("showBackFaces must be true or false.")
        }
        let enabled = value == "true"
        defaults.set(enabled, forKey: "viewerShowBackFaces")
        for window in application.windows {
            for other in views(in: window.contentView) {
                other.showBackFaces = enabled
                other.renderObserver.lod?.showBackFaces = enabled
            }
        }
        return ["showBackFaces": view.showBackFaces]
    }

    func pick(_ arguments: [String: String]) throws -> [String: Any] {
        let view = try viewer(arguments)
        guard let x = Double(arguments["x"] ?? ""), let y = Double(arguments["y"] ?? ""),
            x.isFinite, y.isFinite, (0...1).contains(x), (0...1).contains(y)
        else {
            throw failure("x and y must be normalized 0–1 coordinates, measured from the top-left of the viewport.")
        }
        guard let artifact = view.scene?.rootNode.childNode(withName: "artifact", recursively: false) else {
            throw failure("No artifact is loaded.")
        }
        let point = NSPoint(x: x * view.bounds.width, y: (view.isFlipped ? y : 1 - y) * view.bounds.height)
        guard
            let hit = view.hitTest(point, options: [.rootNode: artifact, .backFaceCulling: !view.showBackFaces]).first
        else {
            return ["hit": false, "x": x, "y": y]
        }
        let uv = hit.textureCoordinates(withMappingChannel: 0)
        let eye = view.pointOfView?.worldPosition ?? SCNVector3Zero
        let delta = hit.worldCoordinates
        let distance = sqrt(
            pow(Double(delta.x - eye.x), 2) + pow(Double(delta.y - eye.y), 2) + pow(Double(delta.z - eye.z), 2))
        return [
            "hit": true, "position": vector(hit.worldCoordinates), "normal": vector(hit.worldNormal),
            "node": hit.node.name ?? "artifact", "geometryElement": hit.geometryIndex,
            "faceIndex": hit.faceIndex, "uv": [uv.x, uv.y], "distance": distance,
            "note": "Face index belongs to this displayed geometry element, not necessarily the pipeline mesh.",
        ]
    }

    func capture(_ arguments: [String: String]) throws -> [String: Any] {
        let view = try viewer(arguments)
        let image = view.snapshot()
        guard let tiff = image.tiffRepresentation, let bitmap = NSBitmapImageRep(data: tiff),
            let png = bitmap.representation(using: .png, properties: [:])
        else { throw failure("Snapshot failed.") }
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("echo-ansight", isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let path = directory.appendingPathComponent("viewport-\(UUID().uuidString).png")
        try png.write(to: path, options: .atomic)
        return [
            "path": path.path, "camera": camera(view), "model": view.artifactIdentity,
            "width": bitmap.pixelsWide, "height": bitmap.pixelsHigh,
        ]
    }

    func meshParts(_ view: ArtifactSceneView) -> [DiagnosticMeshPart] {
        guard let artifact = view.scene?.rootNode.childNode(withName: "artifact", recursively: false) else { return [] }
        func collect(_ node: SCNNode) -> [DiagnosticMeshPart] {
            guard !node.isHidden else { return [] }
            var result: [DiagnosticMeshPart] = []
            if let geometry = node.geometry, let source = geometry.sources(for: .vertex).first {
                result.append(
                    DiagnosticMeshPart(
                        vertices: source, elements: geometry.elements, transform: node.simdWorldTransform))
            }
            for child in node.childNodes { result += collect(child) }
            return result
        }
        return collect(artifact)
    }

    private func views(in parent: NSView?) -> [ArtifactSceneView] {
        guard let parent else { return [] }
        if let view = parent as? ArtifactSceneView { return [view] }
        return parent.subviews.flatMap { views(in: $0) }
    }

    private func vector(_ value: SCNVector3) -> [Double] { [value.x, value.y, value.z] }

    private func vectorArgument(_ value: String?) throws -> SIMD3<Float> {
        guard let data = value?.data(using: .utf8), let values = try? JSONDecoder().decode([Float].self, from: data),
            values.count == 3, values.allSatisfy({ $0.isFinite && abs($0) <= 10_000_000 })
        else {
            throw failure("position and target must be JSON arrays of three finite coordinates within ±10,000,000.")
        }
        return SIMD3(values[0], values[1], values[2])
    }

    private func failure(_ message: String) -> NSError {
        NSError(domain: "EchoDiagnostics", code: 1, userInfo: [NSLocalizedDescriptionKey: message])
    }
}
