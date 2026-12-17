import SceneKit

@MainActor
enum CoverageSceneBuilder {
    static func make(_ data: CoverageSceneData) -> SCNScene {
        let scene = CoverageReviewScene()
        let colours = [
            CGColor(gray: 0.5, alpha: 1), CGColor(red: 0.95, green: 0.2, blue: 0.2, alpha: 1),
            CGColor(red: 1, green: 0.6, blue: 0.1, alpha: 1), CGColor(red: 0.2, green: 0.75, blue: 0.4, alpha: 1),
        ]
        for band in 0..<4 {
            let geometry: SCNGeometry
            if let mesh = data.mesh {
                var indices = Data()
                for triangle in data.bands.indices where data.bands[triangle] == band {
                    indices.append(mesh.indices.subdata(in: triangle * 12..<(triangle + 1) * 12))
                }
                let source = SCNGeometrySource(
                    data: mesh.positions, semantic: .vertex, vectorCount: mesh.vertexCount,
                    usesFloatComponents: true, componentsPerVector: 3, bytesPerComponent: 4, dataOffset: 0,
                    dataStride: 12)
                geometry = SCNGeometry(
                    sources: [source],
                    elements: [
                        SCNGeometryElement(
                            data: indices, primitiveType: .triangles, primitiveCount: indices.count / 12,
                            bytesPerIndex: 4)
                    ])
            } else {
                let points = data.evidence.positions.indices.filter { data.bands[$0] == band }.map {
                    SCNVector3(data.evidence.positions[$0])
                }
                let element = SCNGeometryElement(indices: Array(0..<UInt32(points.count)), primitiveType: .point)
                element.pointSize = 5
                element.minimumPointScreenSpaceRadius = 2
                element.maximumPointScreenSpaceRadius = 5
                geometry = SCNGeometry(sources: [SCNGeometrySource(vertices: points)], elements: [element])
            }
            let material = SCNMaterial()
            material.diffuse.contents = colours[band]
            material.lightingModel = .constant
            material.isDoubleSided = true
            geometry.materials = [material]
            let node = SCNNode(geometry: geometry)
            node.name = "coverage-band-\(band)"
            scene.rootNode.addChildNode(node)
        }
        let centre: SIMD3<Float>
        // Each band references the same mesh positions. SceneKit can return a
        // zero radius for their parent even when the geometry has valid bounds.
        let bounds = scene.rootNode.childNodes.map(\.boundingSphere).max { $0.radius < $1.radius }
        if data.mesh != nil, let bounds, bounds.radius > 0 {
            centre = SIMD3(Float(bounds.center.x), Float(bounds.center.y), Float(bounds.center.z))
            scene.framingRadius = max(0.01, Double(bounds.radius))
        } else {
            let framing = ReviewFraming(
                points: data.evidence.positions.map { [Double($0.x), Double($0.y), Double($0.z)] }, cameraCentres: [])
            centre = SIMD3<Float>(framing.centre.map(Float.init))
            scene.framingRadius = framing.extent * sqrt(3) / 2
        }
        let extent = Float(scene.framingRadius * 2)
        let target = SCNNode()
        target.name = "review-orbit-target"
        target.simdPosition = centre
        scene.rootNode.addChildNode(target)
        let camera = SCNNode()
        camera.name = "review-camera"
        camera.camera = SCNCamera()
        camera.camera?.projectionDirection = .vertical
        camera.camera?.zNear = Double(extent) / 10000
        camera.camera?.zFar = Double(extent) * 20
        let distance = Float(
            ReviewCameraFraming.distance(radius: scene.framingRadius, aspectRatio: 1, verticalFieldOfView: 60))
        camera.simdPosition = centre + simd_normalize(SIMD3<Float>(0.55, 0.3, 1)) * distance
        camera.look(at: SCNVector3(centre))
        scene.rootNode.addChildNode(camera)
        return scene
    }
}
