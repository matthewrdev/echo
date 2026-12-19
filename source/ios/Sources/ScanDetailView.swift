import EchoMobile
import SceneKit
import SwiftUI

struct ScanDetailView: View {
    let library: ScanLibrary
    let url: URL
    @State private var model: URL?
    @State private var error: String?
    @State private var scene: SCNScene?

    var body: some View {
        VStack {
            if let scene, let model {
                SceneView(
                    scene: scene, pointOfView: scene.rootNode.childNode(withName: "scan-camera", recursively: false),
                    options: [.allowsCameraControl, .autoenablesDefaultLighting])
                HStack {
                    ShareLink("Share GLB", item: model)
                    ShareLink("Share scan", item: url)
                }.buttonStyle(.bordered)
                Text("GLB contains the mesh in metres. The scan includes any aligned photos.").font(.caption).padding()
            } else if let error {
                Text(error)
            } else {
                ProgressView("Preparing mesh…")
            }
        }
        .navigationTitle("LiDAR scan")
        .task {
            do {
                let output = try await library.export(url)
                try Task.checkCancellation()
                let mesh = try await Task.detached { try MobileMeshReader().read(output) }.value
                let normalData = await Task.detached { MobileMeshEditing.normals(mesh) }.value
                let loaded = ScanPreviewScene.make(mesh: mesh, normalData: normalData)
                model = output
                scene = loaded
            } catch { self.error = error.localizedDescription }
        }
    }
}
