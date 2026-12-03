import SwiftUI

struct LivePreviewControls: View {
    @ObservedObject var workspace: WorkspaceViewModel

    var body: some View {
        HStack(spacing: 12) {
            Picker(
                "Results",
                selection: Binding(
                    get: { workspace.outputMode },
                    set: { workspace.setOutputMode($0) })
            ) {
                ForEach(ProcessingOutputMode.allCases) { mode in
                    Text(mode.title).tag(mode)
                }
            }
            .fixedSize()
            .accessibilityIdentifier("processing.outputMode")
            Text(
                workspace.outputMode == .full
                    ? "Live previews may slow processing."
                    : "Resume is available. Progress continues updating."
            )
            .foregroundStyle(.secondary)
            Spacer(minLength: 0)
        }
        .font(.caption)
        .help(
            "Choose live previews, completed-stage results, or results when the run finishes. All modes keep resumable checkpoints and the same reconstruction quality."
        )
    }
}
