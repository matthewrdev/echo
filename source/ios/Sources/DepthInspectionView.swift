import EchoMobile
import SwiftUI
import UIKit

struct DepthInspectionView: View {
    let depthURL: URL
    let saved: SavedDesktopReview
    @State private var opacity = 0.65
    @State private var depth: UIImage?
    @State private var photograph: UIImage?
    @State private var composite: UIImage?
    @State private var summary: MobileDepthSummary?
    @State private var error: String?

    var body: some View {
        VStack {
            if let composite {
                AtlasZoomView(image: composite)
            } else if let error {
                ContentUnavailableView("Depth unavailable", systemImage: "photo", description: Text(error))
            } else {
                ProgressView("Loading depth…")
            }
            if let summary {
                Text(
                    "\(summary.width) × \(summary.height) · \(Int(Double(summary.supportedSamples) / Double(max(1, summary.totalSamples)) * 100))% supported depth"
                )
                .font(.caption)
                Text(
                    String(
                        format: "Display range (2–98%%): %.2f–%.2f %@", summary.near, summary.far,
                        saved.review.georeferenced ? "m" : "model units")
                ).font(.caption)
            }
            HStack {
                Text("Photo")
                Slider(value: $opacity, in: 0...1).accessibilityLabel("Depth overlay opacity")
                Text("Depth")
            }.padding(.horizontal)
            Text("Green is nearer; purple is farther. Black has no supported depth. Pinch to zoom.")
                .font(.caption).foregroundStyle(.secondary).padding()
            if photograph == nil && depth != nil {
                Text("The source photo is unavailable offline.").font(.caption)
            }
        }
        .navigationTitle("Inspect depth")
        .task {
            depth = UIImage(contentsOfFile: depthURL.path)
            if let data = try? Data(contentsOf: depthURL.deletingPathExtension().appendingPathExtension("json")) {
                summary = try? JSONDecoder().decode(MobileDepthSummary.self, from: data)
            }
            let id = depthURL.deletingPathExtension().lastPathComponent
            if let photo = saved.review.photos.first(where: { $0.id == id }) {
                photograph = UIImage(contentsOfFile: saved.photoURL(photo).path)
            }
            if depth == nil { error = "The saved depth preview could not be read." }
            render()
        }
        .onChange(of: opacity) { _, _ in render() }
    }

    private func render() {
        guard let depth else { return }
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        composite = UIGraphicsImageRenderer(size: depth.size, format: format).image { _ in
            let rectangle = CGRect(origin: .zero, size: depth.size)
            photograph?.draw(in: rectangle)
            depth.draw(in: rectangle, blendMode: .normal, alpha: photograph == nil ? 1 : opacity)
        }
    }
}
