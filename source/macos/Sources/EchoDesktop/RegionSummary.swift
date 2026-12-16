import SwiftUI

struct RegionSummary: View {
    @ObservedObject var workspace: WorkspaceViewModel

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                Text("New run inputs").font(.headline)
                if let preview = workspace.regionPreview {
                    LabeledContent("Enabled selection", value: preview.initial.formatted())
                    ForEach(Array(preview.steps.enumerated()), id: \.element.id) { index, step in
                        let before = index == 0 ? preview.initial : preview.steps[index - 1].remaining
                        if let filter = workspace.selectedProjectArtifact.filters?.first(where: { $0.id == step.id }) {
                            VStack(alignment: .leading, spacing: 3) {
                                Text(filter.title).fontWeight(.medium)
                                Text("\(before) → \(step.remaining) images").foregroundStyle(.secondary)
                                let names = workspace.projectCatalog.geoPolygons.filter {
                                    filter.polygonIds.contains($0.id)
                                }.map(\.name)
                                Text(
                                    (names + filter.imageSets + [filter.boundary?.name].compactMap { $0 }).joined(
                                        separator: " · ")
                                )
                                .font(.caption).foregroundStyle(.secondary)
                                if let buffer = filter.bufferMetres, buffer > 0 {
                                    Text("\(buffer.formatted()) m buffer applied outside the drawn outline").font(
                                        .caption)
                                }
                            }
                        }
                    }
                }
                Divider()
                Text("Map outlines").font(.headline)
                Label("Output", systemImage: "square").foregroundStyle(.green)
                Label("Filter polygon", systemImage: "square").foregroundStyle(.orange)
                Label("Exclusion", systemImage: "square").foregroundStyle(.red)
                Divider()
                Text("Processing").font(.headline)
                ForEach(PipelineStage.allCases) { stage in
                    Button {
                        workspace.showArtifact(stage)
                    } label: {
                        HStack {
                            Text(stage.shortTitle)
                            Spacer()
                            Text(workspace.stageStatus(stage)).foregroundStyle(.secondary).font(.caption)
                        }.contentShape(Rectangle())
                    }.buttonStyle(.plain)
                }
            }.frame(maxWidth: .infinity, alignment: .leading).padding(.trailing, 6)
        }
    }
}
