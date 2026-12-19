import Metal
import SceneKit

package struct OrthographicImage {
    package init() {}
    package func render(artifact: SCNNode, camera: SCNNode?) throws -> Data {
        guard let camera, let geometry = artifact.geometry, let device = MTLCreateSystemDefaultDevice() else {
            throw ModelRenderError(message: "A visible mesh, camera and Metal device are required.")
        }
        let scene = SCNScene()
        scene.background.contents = NSColor.clear
        scene.rootNode.addChildNode(SCNNode(geometry: geometry))
        let view = SCNNode()
        let lens = SCNCamera()
        view.camera = lens
        view.simdOrientation = camera.simdWorldOrientation
        scene.rootNode.addChildNode(view)
        let sphere = artifact.boundingSphere
        let radius = max(0.001, Double(sphere.radius))
        let front = view.worldFront
        let centre = sphere.center
        view.position = SCNVector3(
            centre.x - front.x * radius * 2, centre.y - front.y * radius * 2, centre.z - front.z * radius * 2)
        lens.usesOrthographicProjection = true
        lens.orthographicScale = radius * 1.02
        lens.zNear = radius * 0.1
        lens.zFar = radius * 4
        let renderer = SCNRenderer(device: device, options: nil)
        renderer.scene = scene
        renderer.pointOfView = view
        let image = renderer.snapshot(atTime: 0, with: CGSize(width: 4096, height: 4096), antialiasingMode: .none)
        guard let tiff = image.tiffRepresentation, let bitmap = NSBitmapImageRep(data: tiff),
            let png = bitmap.representation(using: .png, properties: [:])
        else {
            throw ModelRenderError(message: "Unable to encode the orthographic image.")
        }
        return png
    }
}
