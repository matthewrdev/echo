import SceneKit

struct TileBounds {
    func colour(level: Int) -> NSColor {
        [NSColor.systemTeal, .systemGreen, .systemPurple, .systemPink, .systemYellow][min(level, 4)]
    }

    func make(_ tile: TileNode, level: Int) -> SCNNode {
        let low = tile.bounds[0]
        let high = tile.bounds[1]
        let corners = (0..<8).map { index in
            SCNVector3(
                index & 1 == 0 ? low[0] : high[0], index & 2 == 0 ? low[1] : high[1],
                index & 4 == 0 ? low[2] : high[2])
        }
        let edges: [UInt32] = [0, 1, 0, 2, 0, 4, 1, 3, 1, 5, 2, 3, 2, 6, 3, 7, 4, 5, 4, 6, 5, 7, 6, 7]
        let geometry = SCNGeometry(
            sources: [SCNGeometrySource(vertices: corners)],
            elements: [SCNGeometryElement(indices: edges, primitiveType: .line)])
        let material = SCNMaterial()
        material.diffuse.contents = colour(level: level)
        material.lightingModel = .constant
        material.readsFromDepthBuffer = false
        material.writesToDepthBuffer = false
        geometry.materials = [material]
        let node = SCNNode(geometry: geometry)
        node.name = "lod-bounds-" + tile.id
        node.renderingOrder = 100
        node.isHidden = true
        return node
    }
}
