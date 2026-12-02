import SwiftUI

struct MeshMeasurementView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var result: MeshMeasurementResult?
    @State private var error: String?
    @State private var surface = MeshMeasurementSurface.model

    var body: some View {
        Form {
            Picker("Measure", selection: $surface) {
                ForEach(MeshMeasurementSurface.allCases) { option in
                    Text(option.title).tag(option)
                }
            }
            Text(surface.explanation).font(.caption).foregroundStyle(.secondary)
            if let result {
                LabeledContent("Measured surface", value: result.surfaceTitle)
                LabeledContent("Surface area", value: "\(result.surfaceArea.formatted()) \(result.areaUnit)")
                if let volume = result.enclosedVolume {
                    LabeledContent("Enclosed shell volume", value: "\(volume.formatted()) \(result.volumeUnit)")
                } else {
                    Text("Volume is unavailable because this mesh is empty, open or has topology defects.")
                        .foregroundStyle(.secondary)
                }
                LabeledContent("Shells", value: result.components.formatted())
                LabeledContent("Open edges", value: result.boundaryEdges.formatted())
                LabeledContent(
                    "Topology defects",
                    value: (result.nonManifoldEdges + result.windingConflicts + result.degenerateFaces).formatted())
                Text(result.volumeDefinition).font(.caption).foregroundStyle(.secondary)
                if result.lengthUnit != "metres" {
                    Text("This reconstruction has no geographic metric scale. Measurements use model units.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            } else if let error {
                Text(error).foregroundStyle(.red)
            } else {
                ProgressView("Measuring \(surface.title.lowercased())…")
            }
        }
        .formStyle(.grouped)
        .task(id: surface) {
            result = nil
            error = nil
            do {
                let measured = try await workspace.measureVolume(surface: surface)
                try Task.checkCancellation()
                result = measured
            } catch is CancellationError {
                return
            } catch {
                guard !Task.isCancelled else { return }
                self.error = error.localizedDescription
            }
        }
    }
}
