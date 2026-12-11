import EchoMobile
import SceneKit
import SwiftUI

struct PhotoSupportView: View {
    let saved: SavedDesktopReview
    @State private var scene: SCNScene?
    @State private var samples: [PhotoSupportSample] = []
    @State private var angles = true
    @State private var selected: Int?
    @State private var error: String?

    private var weak: [PhotoSupportSample] {
        Array(
            samples.filter { $0.photoIDs.count >= 2 && $0.angleDegrees < 15 }
                .sorted { $0.angleDegrees < $1.angleDegrees }.prefix(8))
    }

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
                Text(angles ? "Red < 5° · orange < 15° · green ≥ 15°" : "Red < 2 photos · orange 2 · green 3+")
                    .font(.caption)
                Text(
                    "Recorded sparse-point observations. Pair-based reconstruction normally retains two photos per point. Colours do not measure surface completeness or accuracy."
                )
                .font(.caption2).foregroundStyle(.secondary).padding(.horizontal)
                List {
                    Section("Suggested next viewpoints") {
                        if weak.isEmpty { Text("No narrow-angle pairs in the saved sample.") }
                        ForEach(Array(weak.enumerated()), id: \.element.id) { index, sample in
                            Button {
                                selected = sample.id
                                rebuild()
                            } label: {
                                Label(
                                    "Region \(index + 1) · \(sample.angleDegrees, specifier: "%.1f")° separation",
                                    systemImage: "viewfinder")
                            }
                        }
                        Text(
                            "Select a region to show a blue suggested viewpoint and a line to its target. It is an approximate 30° side-step from a recorded view, not a flight path; obstacles and access are not evaluated."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                    }
                }.frame(maxHeight: 220)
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
            let radius = max(0.0001, (result as? ReviewScene)?.framingRadius ?? 1) * 0.004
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
            if let sample = samples.first(where: { $0.id == selected }), let position = sample.suggestedPosition {
                let marker = SCNNode(geometry: SCNSphere(radius: radius * 4))
                marker.geometry?.firstMaterial?.diffuse.contents = UIColor.systemBlue
                marker.position = SCNVector3(position)
                result.rootNode.addChildNode(marker)
                let line = SCNGeometry(
                    sources: [SCNGeometrySource(vertices: [SCNVector3(position), SCNVector3(sample.position)])],
                    elements: [SCNGeometryElement(indices: [UInt32(0), 1], primitiveType: .line)])
                line.firstMaterial?.diffuse.contents = UIColor.systemBlue
                result.rootNode.addChildNode(SCNNode(geometry: line))
            }
            scene = result
        } catch { self.error = error.localizedDescription }
    }
}
