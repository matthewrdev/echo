import SwiftUI

struct ProcessingSettingsView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var draft = ProcessingSettings()
    @State private var stage: PipelineStage?

    init(workspace: WorkspaceViewModel) {
        self.workspace = workspace
        _stage = State(initialValue: nil)
    }

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 5) {
                sectionButton("General processing", stage: nil)
                Divider().padding(.vertical, 6)
                ForEach(PipelineStage.allCases) { item in
                    sectionButton(item.title, stage: item)
                }
                Spacer()
            }.padding(12).frame(width: 220)
            Divider()
            VStack(alignment: .leading, spacing: 12) {
                if let stage {
                    Text(stage.title).font(.title2.bold())
                    StageSettingsEditor(
                        stage: stage, settings: $draft, imageCount: workspace.inspection?.project.images.count ?? 0)
                } else {
                    Text("General processing").font(.title2.bold())
                    ScrollView {
                        VStack(alignment: .leading, spacing: 12) {
                            ProcessingKindEditor(settings: $draft)
                            Divider()
                            PagingSettingsEditor(settings: $draft)
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
                if let current = workspace.inspection?.project.settings,
                    let changed = ProcessingImpact().firstChangedStage(from: current, to: draft)
                {
                    Label(ProcessingImpact().warning(from: changed), systemImage: "exclamationmark.triangle.fill")
                        .font(.callout).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
                }
                Divider()
                HStack {
                    Text("Applies to new runs. Resuming uses saved settings.")
                        .font(.caption).foregroundStyle(.secondary)
                    Spacer()
                    Button(workspace.busy ? "Saving…" : "Save") { workspace.save(settings: draft) }
                        .buttonStyle(.borderedProminent).disabled(!workspace.canEdit)
                }
                if workspace.status == "Processing settings saved." {
                    Label("Saved", systemImage: "checkmark.circle").font(.caption).foregroundStyle(.green)
                }
            }.padding(20).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
        .onChange(of: draft.faceLimit) { _, limit in
            draft.lodTriangleBudgets = draft.lodTriangleBudgets?.map { min($0, max(1, limit)) }
        }
        .onAppear { if let settings = workspace.inspection?.project.settings { draft = settings } }
    }

    private func sectionButton(_ title: String, stage item: PipelineStage?) -> some View {
        Button {
            stage = item
        } label: {
            Text(title).font(.callout).frame(maxWidth: .infinity, alignment: .leading).padding(10)
                .background(
                    stage == item ? Color.accentColor.opacity(0.15) : Color.clear,
                    in: RoundedRectangle(cornerRadius: 6)
                )
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(stage == item ? .isSelected : [])
    }
}
