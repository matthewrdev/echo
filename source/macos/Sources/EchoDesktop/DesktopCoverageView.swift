import EchoMobile
import EchoRendering
import SwiftUI

struct DesktopCoverageView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var sparse: DesktopReview?
    @State private var dense: DesktopReview?
    @State private var useDense = false
    @State private var error: String?
    @State private var modelURL: URL?
    @State private var meshURL: URL?

    private var surfaceLoader: (@Sendable () throws -> MobileMesh)? {
        guard let meshURL else { return nil }
        return {
            let surface: Surface = try ArtifactJSONReader().read(meshURL)
            return try MobileMesh.coverageSurface(vertices: surface.vertices, faces: surface.faces)
        }
    }

    var body: some View {
        VStack {
            if let sparse {
                if dense != nil {
                    Picker("Point source", selection: $useDense) {
                        Text("Dense cloud").tag(true)
                        Text("Sparse photo observations").tag(false)
                    }.pickerStyle(.segmented).padding(.horizontal)
                }
                CoverageEvidenceView(
                    review: useDense ? dense ?? sparse : sparse, modelURL: modelURL, loadSurface: surfaceLoader
                )
                .id(useDense)
            } else if error == nil {
                ProgressView("Loading coverage evidence…")
            }
            if let error { Text(error).font(.caption).foregroundStyle(.secondary).padding() }
        }.task {
            do {
                let report = try await workspace.loadQualityReport()
                sparse = report
                guard let run = workspace.savedRun(id: report.runId) else { return }
                let root = URL(fileURLWithPath: workspace.root)
                if let path = run.artifacts["export"] {
                    let url = root.appendingPathComponent(path).appendingPathComponent("cliff.glb")
                    if FileManager.default.fileExists(atPath: url.path) { modelURL = url }
                }
                if let path = run.artifacts["mesh"] {
                    meshURL = root.appendingPathComponent(path).appendingPathComponent("mesh.json")
                }
                if let path = run.artifacts["cloud"] {
                    let folder = root.appendingPathComponent(path)
                    dense = try await Task.detached {
                        let metadata = try PackedPreviewReader().cloud(
                            Data(contentsOf: folder.appendingPathComponent("cloud.bin")), includePreview: false)
                        let bytes = try Data(
                            contentsOf: folder.appendingPathComponent("cloud.ply"), options: .mappedIfSafe)
                        return try DenseCloudCoverage().review(
                            bytes: bytes, expectedCount: metadata.retainedSamples, source: report)
                    }.value
                }
            } catch { self.error = error.localizedDescription }
        }
    }
}
