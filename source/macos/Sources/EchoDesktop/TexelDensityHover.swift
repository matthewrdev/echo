import EchoDensity
import SceneKit
import SwiftUI

@MainActor
final class TexelDensityHover: ObservableObject {
    @Published private(set) var face: Int?
    private var pending: Task<Void, Never>?

    func clear() {
        pending?.cancel()
        pending = nil
        if face != nil { face = nil }
    }

    func update(in view: ArtifactSceneView, at point: CGPoint) {
        pending?.cancel()
        pending = Task { [weak view] in
            // Avoid repeated mesh intersections while the pointer sweeps across the viewport.
            try? await Task.sleep(for: .milliseconds(45))
            guard !Task.isCancelled, let view else { return }
            inspect(in: view, at: point)
        }
    }

    func inspect(in view: ArtifactSceneView, at point: CGPoint) {
        guard let node = view.scene?.rootNode.childNode(withName: "artifact", recursively: false) else {
            clear()
            return
        }
        let hit = view.hitTest(
            point,
            options: [
                .rootNode: node, .ignoreChildNodes: true, .backFaceCulling: !view.showBackFaces,
                .searchMode: SCNHitTestSearchMode.closest.rawValue,
            ]
        ).first
        let index = hit?.node === node ? hit?.faceIndex : nil
        if face != index { face = index }
    }
}
