import SceneKit

struct MeshFaceVisibility {
    func apply(to scene: SCNScene?, showBackFaces: Bool) {
        guard let artifact = scene?.rootNode.childNode(withName: "artifact", recursively: false) else { return }
        apply(to: artifact, showBackFaces: showBackFaces)
    }

    func apply(to node: SCNNode, showBackFaces: Bool) {
        if let geometry = node.geometry, geometry.elements.contains(where: { $0.primitiveType == .triangles }) {
            for material in geometry.materials {
                material.isDoubleSided = showBackFaces
                material.cullMode = .back
            }
        }
        for child in node.childNodes { apply(to: child, showBackFaces: showBackFaces) }
    }
}
