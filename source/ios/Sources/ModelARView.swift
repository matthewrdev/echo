import ARKit
import AVFoundation
import SwiftUI

struct ModelARView: View {
    let geometry: SCNGeometry
    let placement: ModelPlacement
    @Environment(\.dismiss) private var dismiss
    @State private var fullSize = false
    @State private var permission: Bool?
    @State private var status = "Scan a level surface, then tap to place the model."

    var body: some View {
        ZStack {
            if permission == true {
                ModelARSurface(geometry: geometry, placement: placement, fullSize: fullSize) { status = $0 }
                    .ignoresSafeArea()
            } else if permission == false {
                ContentUnavailableView(
                    "Camera access required", systemImage: "camera",
                    description: Text("Allow camera access for Echo in Settings."))
            } else {
                ProgressView()
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .safeAreaInset(edge: .top) {
            HStack {
                Button("Done") { dismiss() }
                Spacer()
                Text(ARWorldTrackingConfiguration.supportsSceneReconstruction(.mesh) ? "LiDAR mesh" : "Plane detection")
                    .font(.caption)
            }.padding().background(.regularMaterial)
        }
        .safeAreaInset(edge: .bottom) {
            if permission == true {
                VStack(spacing: 10) {
                    if placement.metric {
                        Picker("Scale", selection: $fullSize) {
                            Text("Tabletop").tag(false)
                            Text("Full size").tag(true)
                        }.pickerStyle(.segmented)
                    }
                    Text(status)
                    Text(
                        placement.metric
                            ? "Manual placement. Scale depends on reconstruction accuracy."
                            : "Tabletop only. Physical scale unknown."
                    )
                    .font(.caption)
                }.multilineTextAlignment(.center).padding().background(.regularMaterial)
            }
        }
        .task { permission = await AVCaptureDevice.requestAccess(for: .video) }
    }
}
