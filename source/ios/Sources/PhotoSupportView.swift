import EchoMobile
import SceneKit
import SwiftUI

struct PhotoSupportView: View {
    let saved: SavedDesktopReview
    @State private var scene: SCNScene?
    @State private var samples: [PhotoSupportSample] = []
    @State private var angles = true
    @State private var error: String?

    var body: some View {
        VStack {
            if samples.isEmpty {
                ContentUnavailableView(
                    "Photo support unavailable", systemImage: "camera.metering.unknown",
                    description: Text(error ?? "Process these photos again to retain their recorded observation pairs.")
                )
            } else {
                Picker("Colour by", selection: $angles) {
                    Text("Viewing angle").tag(true)
                    Text("Photo count").tag(false)
                }.pickerStyle(.segmented).padding(.horizontal)
                if let scene { ReviewViewport(scene: scene, onSelect: { _ in }) }
                HStack(spacing: 18) {
                    Label {
                        Text(angles ? "< 5°" : "< 2 photos")
                    } icon: {
                        Circle().fill(.red).frame(width: 10, height: 10)
                    }
                    Label {
                        Text(angles ? "5–15°" : "2 photos")
                    } icon: {
                        Circle().fill(.orange).frame(width: 10, height: 10)
                    }
                    Label {
                        Text(angles ? "≥ 15°" : "3+ photos")
                    } icon: {
                        Circle().fill(.green).frame(width: 10, height: 10)
                    }
                }.font(.caption).padding(.bottom, 8)
            }
        }.navigationTitle("Photo support").navigationBarTitleDisplayMode(.inline)
            .onChange(of: angles) { _, _ in rebuild() }
            .task {
                samples = PhotoSupportSample.samples(in: saved.review)
                rebuild()
            }
    }

    private func rebuild() {
        do {
            let result = try ReviewSceneFactory().make(review: saved.review, mesh: nil, camerasVisible: true)
            result.rootNode.childNode(withName: "review-points", recursively: false)?.removeFromParentNode()
            // Batch points by colour, avoiding thousands of individual SceneKit nodes.
            for band in 0..<3 {
                let points = samples.filter { sample in
                    let value = angles ? sample.angleDegrees : Double(sample.photoIDs.count)
                    return (value < (angles ? 5 : 2) ? 0 : value < (angles ? 15 : 3) ? 1 : 2) == band
                }.map { SCNVector3($0.position) }
                guard !points.isEmpty else { continue }
                let source = SCNGeometrySource(vertices: points)
                let indices = Array(0..<UInt32(points.count))
                let element = SCNGeometryElement(indices: indices, primitiveType: .point)
                element.pointSize = 5
                element.minimumPointScreenSpaceRadius = 2
                element.maximumPointScreenSpaceRadius = 5
                let geometry = SCNGeometry(sources: [source], elements: [element])
                geometry.firstMaterial?.diffuse.contents = [UIColor.systemRed, .systemOrange, .systemGreen][band]
                geometry.firstMaterial?.lightingModel = .constant
                result.rootNode.addChildNode(SCNNode(geometry: geometry))
            }
            scene = result
        } catch { self.error = error.localizedDescription }
    }
}
