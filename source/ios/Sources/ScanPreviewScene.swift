import EchoMobile
import SceneKit

enum ScanPreviewScene {
    static func make(mesh: MobileMesh, normalData: Data) -> SCNScene {
        let loaded = SCNScene()
        let positions = SCNGeometrySource(
            data: mesh.positions, semantic: .vertex, vectorCount: mesh.vertexCount,
            usesFloatComponents: true, componentsPerVector: 3, bytesPerComponent: 4, dataOffset: 0,
            dataStride: 12)
        let normals = SCNGeometrySource(
            data: normalData, semantic: .normal,
            vectorCount: mesh.vertexCount, usesFloatComponents: true, componentsPerVector: 3,
            bytesPerComponent: 4, dataOffset: 0, dataStride: 12)
        let elements = SCNGeometryElement(
            data: mesh.indices, primitiveType: .triangles,
            primitiveCount: mesh.triangleCount, bytesPerIndex: 4)
        let geometry = SCNGeometry(sources: [positions, normals], elements: [elements])
        let material = SCNMaterial()
        material.diffuse.contents = UIColor.lightGray
        material.isDoubleSided = true
        geometry.materials = [material]
        loaded.rootNode.addChildNode(SCNNode(geometry: geometry))
        let sphere = loaded.rootNode.boundingSphere
        let camera = SCNNode()
        let radius = max(0.1, sphere.radius)
        camera.name = "scan-camera"
        camera.camera = SCNCamera()
        camera.camera?.zNear = Double(radius) * 0.001
        camera.camera?.zFar = Double(radius) * 100
        camera.position = SCNVector3(sphere.center.x, sphere.center.y + radius, sphere.center.z + radius * 3)
        camera.look(at: sphere.center)
        loaded.rootNode.addChildNode(camera)
        return loaded
    }
}
