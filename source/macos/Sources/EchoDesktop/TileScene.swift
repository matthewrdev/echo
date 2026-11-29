import EchoRendering
import SceneKit
import SwiftUI

@MainActor
final class TileScene: ObservableObject {
    let manifest: TileManifest
    private let directory: URL
    private let glb: GlbAssetReader
    private let artifact: SCNNode
    private var nodes: [String: SCNNode] = [:]
    private var boxes: [String: SCNNode] = [:]
    private var pending: Task<Void, Never>?
    private var failed: Set<String> = []
    private var generation = UUID()
    private var stopped = false
    @Published var level = -1
    @Published var showBounds = false
    @Published var showAllBounds = false
    @Published var targetPixels = 6.0
    @Published private(set) var activeTiles: [String] = []
    @Published private(set) var triangles = 0
    @Published private(set) var loading = false
    @Published private(set) var error: String?

    init(manifest: TileManifest, directory: URL, scene: SCNScene, glb: GlbAssetReader) {
        self.manifest = manifest
        self.directory = directory
        self.glb = glb
        artifact = scene.rootNode.childNode(withName: "artifact", recursively: false) ?? SCNNode()
        let overview = SCNNode(geometry: artifact.geometry)
        artifact.geometry = nil
        artifact.addChildNode(overview)
        nodes[manifest.root.id] = overview
        // Fix the model bounds so fitting never changes as tiles are swapped.
        let bounds = manifest.root.bounds
        artifact.boundingBox = (
            SCNVector3(bounds[0][0], bounds[0][1], bounds[0][2]),
            SCNVector3(bounds[1][0], bounds[1][1], bounds[1][2])
        )
        func addBounds(_ tile: TileNode, depth: Int) {
            let box = TileBounds().make(tile, level: depth)
            boxes[tile.id] = box
            scene.rootNode.addChildNode(box)
            for child in tile.children { addBounds(child, depth: depth + 1) }
        }
        addBounds(manifest.root, depth: 0)
    }

    func update(in renderer: SCNSceneRenderer) {
        guard !stopped else { return }
        guard let cameraNode = renderer.pointOfView?.presentation, let camera = cameraNode.camera,
            let view = renderer as? SCNView, view.bounds.height > 0
        else { return }
        let position = cameraNode.worldPosition
        let axisPixels = camera.projectionDirection == .horizontal ? view.bounds.width : view.bounds.height
        let pixelsPerUnit =
            camera.usesOrthographicProjection
            ? view.bounds.height / max(0.001, 2 * camera.orthographicScale)
            : axisPixels / (2 * tan(camera.fieldOfView * .pi / 360))
        let cut = TileSelection().select(
            root: manifest.root, level: level, camera: SIMD3(position.x, position.y, position.z),
            pixelsPerUnit: pixelsPerUnit, orthographic: camera.usesOrthographicProjection,
            targetPixels: targetPixels, available: Set(nodes.keys))
        let visible = Set(cut.visible.map(\.id))
        SCNTransaction.begin()
        SCNTransaction.animationDuration = 0
        for (id, node) in nodes { node.isHidden = !visible.contains(id) }
        for (id, box) in boxes { box.isHidden = !showBounds || (!showAllBounds && !visible.contains(id)) }
        SCNTransaction.commit()
        let ids = cut.visible.map(\.id).sorted()
        if activeTiles != ids { activeTiles = ids }
        let count = cut.visible.reduce(0) { $0 + $1.triangles }
        if triangles != count { triangles = count }
        // Keep ancestors for instant fallback; release unused branches as the camera moves.
        for id in Array(nodes.keys) where !cut.retained.contains(id) {
            nodes.removeValue(forKey: id)?.removeFromParentNode()
        }
        if pending == nil, let next = cut.requested.first(where: { !failed.contains($0.id) }) {
            load(next)
        }
    }

    func activate() {
        stopped = false
    }

    func stop() {
        stopped = true
        generation = UUID()
        pending?.cancel()
        pending = nil
        loading = false
    }

    func retry() {
        failed.removeAll()
        error = nil
    }

    private func load(_ tile: TileNode) {
        let url = directory.appendingPathComponent(tile.uri)
        let request = generation
        let glb = glb
        loading = true
        pending = Task { [weak self] in
            let worker = Task.detached(priority: .userInitiated) {
                try Task.checkCancellation()
                let asset = try glb.read(url)
                try Task.checkCancellation()
                return SurfaceGeometryBuilder().make(
                    surface: asset.surface, uvs: asset.uvs, texture: asset.image, mode: .textured)
            }
            do {
                let geometry = try await withTaskCancellationHandler(
                    operation: { try await worker.value }, onCancel: { worker.cancel() })
                guard let self, !Task.isCancelled, generation == request else { return }
                let node = SCNNode(geometry: geometry)
                node.name = tile.id
                node.isHidden = true
                nodes[tile.id] = node
                artifact.addChildNode(node)
            } catch {
                guard let self, !Task.isCancelled, generation == request else { return }
                failed.insert(tile.id)
                self.error = "Could not load \(tile.id): \(error.localizedDescription). Keeping its parent visible."
            }
            guard let self, generation == request else { return }
            pending = nil
            loading = false
        }
    }
}
