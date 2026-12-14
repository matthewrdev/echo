import EchoMobile
import ImageIO
import SceneKit
import UIKit

struct ReviewSceneFactory {
    func make(review: DesktopReview, mesh: MobileMesh?, camerasVisible: Bool) throws -> ReviewScene {
        let scene = ReviewScene()
        if let mesh {
            let positions = SCNGeometrySource(
                data: mesh.positions, semantic: .vertex, vectorCount: mesh.vertexCount,
                usesFloatComponents: true, componentsPerVector: 3, bytesPerComponent: 4, dataOffset: 0, dataStride: 12)
            let uvs = SCNGeometrySource(
                data: mesh.textureCoordinates, semantic: .texcoord, vectorCount: mesh.vertexCount,
                usesFloatComponents: true, componentsPerVector: 2, bytesPerComponent: 4, dataOffset: 0, dataStride: 8)
            let elements = SCNGeometryElement(
                data: mesh.indices, primitiveType: .triangles,
                primitiveCount: mesh.triangleCount, bytesPerIndex: 4)
            let normals = SCNGeometrySource(
                data: MobileMeshEditing.normals(mesh), semantic: .normal,
                vectorCount: mesh.vertexCount, usesFloatComponents: true, componentsPerVector: 3,
                bytesPerComponent: 4, dataOffset: 0, dataStride: 12)
            let geometry = SCNGeometry(sources: [positions, uvs, normals], elements: [elements])
            geometry.materials = [SCNMaterial()]
            guard let source = CGImageSourceCreateWithData(mesh.texture as CFData, nil),
                let image = CGImageSourceCreateThumbnailAtIndex(
                    source, 0,
                    [
                        kCGImageSourceCreateThumbnailFromImageAlways: true,
                        kCGImageSourceThumbnailMaxPixelSize: 2048,
                    ] as CFDictionary)
            else { throw MobileError("The model texture could not be read.") }
            geometry.firstMaterial?.diffuse.contents = UIImage(cgImage: image)
            geometry.firstMaterial?.lightingModel = .constant
            geometry.firstMaterial?.isDoubleSided = true
            let artifact = SCNNode(geometry: geometry)
            artifact.name = "review-artifact"
            scene.rootNode.addChildNode(artifact)
        }
        if !review.points.isEmpty {
            let source = SCNGeometrySource(vertices: review.points.map { SCNVector3($0[0], $0[1], $0[2]) })
            let element = SCNGeometryElement(indices: Array(0..<Int32(review.points.count)), primitiveType: .point)
            element.pointSize = 3
            element.minimumPointScreenSpaceRadius = 1.5
            element.maximumPointScreenSpaceRadius = 3
            let geometry = SCNGeometry(sources: [source], elements: [element])
            geometry.materials = [SCNMaterial()]
            geometry.firstMaterial?.diffuse.contents = UIColor.systemTeal
            geometry.firstMaterial?.lightingModel = .constant
            let artifact = SCNNode(geometry: geometry)
            artifact.name = "review-points"
            artifact.isHidden = mesh != nil
            scene.rootNode.addChildNode(artifact)
        }
        let bounds =
            scene.rootNode.childNode(withName: "review-artifact", recursively: false)?.boundingBox
            ?? scene.rootNode.boundingBox
        let framing =
            mesh == nil
            ? ReviewFraming(points: review.points, cameraCentres: review.cameras.map(\.centre))
            : ReviewFraming(
                points: [
                    [Double(bounds.min.x), Double(bounds.min.y), Double(bounds.min.z)],
                    [Double(bounds.max.x), Double(bounds.max.y), Double(bounds.max.z)],
                ], cameraCentres: [])
        let extent = Float(framing.extent)
        scene.framingRadius = framing.extent * sqrt(3) / 2
        let cameras = SCNNode()
        cameras.name = "review-cameras"
        cameras.isHidden = !camerasVisible
        scene.rootNode.addChildNode(cameras)
        for camera in review.cameras {
            let node = cameraNode(camera, size: CGFloat(extent) * 0.012)
            cameras.addChildNode(node)
        }
        let centre = SCNVector3(framing.centre[0], framing.centre[1], framing.centre[2])
        let target = SCNNode()
        target.name = "review-orbit-target"
        target.position = centre
        scene.rootNode.addChildNode(target)
        let viewpoint = SCNNode()
        viewpoint.name = "review-camera"
        viewpoint.camera = SCNCamera()
        viewpoint.camera?.projectionDirection = .vertical
        viewpoint.camera?.zNear = Double(extent) / 10000
        viewpoint.camera?.zFar = Double(extent) * 20
        viewpoint.position = SCNVector3(centre.x + extent * 0.65, centre.y + extent * 0.4, centre.z + extent * 1.1)
        viewpoint.look(at: centre, up: SCNVector3(0, 1, 0), localFront: SCNVector3(0, 0, -1))
        scene.rootNode.addChildNode(viewpoint)
        scene.background.contents = UIColor.secondarySystemBackground
        return scene
    }

    private func cameraNode(_ camera: DesktopCamera, size: CGFloat) -> SCNNode {
        let node = SCNNode()
        node.name = camera.imageId
        node.position = SCNVector3(camera.centre[0], camera.centre[1], camera.centre[2])
        let r = camera.rotation.map(Float.init)
        node.simdOrientation = simd_quatf(
            simd_float3x3(
                columns: (
                    SIMD3(r[0], r[3], r[6]), SIMD3(r[1], r[4], r[7]), SIMD3(r[2], r[5], r[8])
                )))
        let tip = SCNVector3Zero
        let corners = [
            SCNVector3(-size, -size * 0.7, size * 1.5), SCNVector3(size, -size * 0.7, size * 1.5),
            SCNVector3(size, size * 0.7, size * 1.5), SCNVector3(-size, size * 0.7, size * 1.5),
        ]
        let vertices = [tip] + corners
        let indices: [Int32] = [0, 1, 0, 2, 0, 3, 0, 4, 1, 2, 2, 3, 3, 4, 4, 1]
        let geometry = SCNGeometry(
            sources: [SCNGeometrySource(vertices: vertices)],
            elements: [SCNGeometryElement(indices: indices, primitiveType: .line)])
        geometry.materials = [SCNMaterial()]
        geometry.firstMaterial?.diffuse.contents = UIColor.systemOrange
        geometry.firstMaterial?.lightingModel = .constant
        node.geometry = geometry
        let sphere = SCNSphere(radius: size * 0.4)
        sphere.segmentCount = 6
        let target = SCNNode(geometry: sphere)
        target.geometry?.materials = [SCNMaterial()]
        target.name = camera.imageId
        target.geometry?.firstMaterial?.diffuse.contents = UIColor.systemOrange
        target.geometry?.firstMaterial?.lightingModel = .constant
        node.addChildNode(target)
        return node
    }
}
