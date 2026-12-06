import SwiftUI

struct ProjectResultsSettings: View {
    @ObservedObject var workspace: WorkspaceViewModel

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Picker(
                "Results during processing",
                selection: Binding(
                    get: { workspace.outputModeOverride },
                    set: { workspace.setOutputModeOverride($0) })
            ) {
                Text("Use global default (\(workspace.defaultOutputMode.title))")
                    .tag(ProcessingOutputMode?.none)
                ForEach(ProcessingOutputMode.allCases) { mode in
                    Text(mode.title).tag(Optional(mode))
                }
            }
            .accessibilityIdentifier("processing.outputMode")
            Text("Applies immediately to this project. Change the global default in Echo → Settings → Processing.")
                .font(.caption).foregroundStyle(.secondary)
            Text(
                "Live previews may slow processing. All modes keep resumable checkpoints and the same reconstruction quality."
            )
            .font(.caption).foregroundStyle(.secondary)
        }
        .modifier(SettingsSearchTarget(targetID: "processingOutputMode"))
    }
}
