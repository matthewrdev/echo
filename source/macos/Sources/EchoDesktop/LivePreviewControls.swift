import SwiftUI

struct LivePreviewControls: View {
    @ObservedObject var workspace: WorkspaceViewModel

    var body: some View {
        HStack(spacing: 12) {
            Toggle(
                "Live updates",
                isOn: Binding(
                    get: { workspace.livePreviewsEnabled },
                    set: { workspace.setLivePreviewsEnabled($0) })
            )
            .toggleStyle(.checkbox)
            .accessibilityIdentifier("processing.liveUpdates")
            Text("Live updating may slow this step.")
                .foregroundStyle(.secondary)
            if !workspace.livePreviewsEnabled {
                Text("Paused · final results will still appear.")
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
        }
        .font(.caption)
        .help("Controls live previews for all processing steps in this project. Processing and saved results continue.")
    }
}
