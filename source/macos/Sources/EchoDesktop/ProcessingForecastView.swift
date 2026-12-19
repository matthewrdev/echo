import SwiftUI

struct ProcessingForecastView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var forecast: ProcessingForecast?

    var body: some View {
        Section("Preflight for a full reconstruction") {
            if let forecast {
                let plan = forecast.preflight
                ForEach(plan.warnings, id: \.self) { message in
                    Label(message, systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
                }
                if let available = forecast.available {
                    LabeledContent("Available on project volume", value: size(available))
                }
                LabeledContent("Depth and confidence maps", value: size(plan.depthBytes))
                if let bytes = forecast.artifactBytes.max() {
                    LabeledContent("Estimated generated files", value: size(bytes))
                    Text("Largest saved artifact total for these photos and settings. Files may be shared across runs.")
                        .foregroundStyle(.secondary)
                }
                Text(
                    "Map size assumes every selected photo aligns. Temporary files and other stages require additional space."
                )
                .foregroundStyle(.secondary)
                if let time = forecast.milliseconds {
                    LabeledContent("Estimated full run", value: PerformanceDuration.format(time))
                    Text(
                        "Median of \(forecast.durations.count) full runs with matching inputs, settings and processor count. Reusing checkpoints can shorten the run."
                    )
                    .foregroundStyle(.secondary)
                } else {
                    Text(
                        "Timing requires a complete export trace with matching inputs, settings and processor count, without reused checkpoints."
                    ).foregroundStyle(.secondary)
                }
                LabeledContent("Suggested first pass", value: plan.recommendation.rawValue)
                Text(plan.recommendation.summary).foregroundStyle(.secondary)
                HStack {
                    Button("Review quality presets") {
                        workspace.settingsSection = .quality
                        workspace.sheet = .settings
                    }
                    Button("Review generated files") { workspace.sheet = .storage }.disabled(!workspace.canEdit)
                }
            } else {
                ProgressView("Checking project and saved runs…")
            }
        }.task(id: workspace.regionIdentity + "/" + (workspace.displayedRun?.id ?? "")) {
            forecast = nil
            let result = await workspace.processingForecast()
            if !Task.isCancelled { forecast = result }
        }
    }

    private func size(_ bytes: Int64) -> String {
        ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }
}
