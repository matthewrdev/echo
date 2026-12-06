import SwiftUI

struct DepthRangePreviewView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let settings: ProcessingSettings
    @State private var preview: DepthRangePreview?
    @State private var loading = false
    @State private var error: String?
    @State private var retryID = 0

    private var requestID: String {
        [
            workspace.root, workspace.depthRangeAlignmentRunID ?? "none",
            String(settings.depthRangeAutomatic), String(settings.depthNear), String(settings.depthFar),
            settings.subjectDistanceMode.rawValue, String(settings.subjectDistanceLimit), String(retryID),
        ].joined(separator: "|")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            if loading {
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small)
                    Text("Estimating depth range from alignment…")
                }
            } else if let error {
                Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(.secondary)
                Button("Retry") { retryID += 1 }
            } else if let preview, let range = preview.overallRange {
                LabeledContent("Estimated search range", value: range).fontWeight(.medium)
                Text("Across \(preview.imageCount) aligned photos. Each photo uses its own near and far bounds.")
                    .foregroundStyle(.secondary)
                if let nearMin = preview.nearMinimum, let nearMax = preview.nearMaximum,
                    let farMin = preview.farMinimum, let farMax = preview.farMaximum
                {
                    LabeledContent("Per-photo near bounds", value: preview.range(nearMin, nearMax))
                    LabeledContent("Per-photo far bounds", value: preview.range(farMin, farMax))
                }
                if let limit = preview.subjectDistanceLimit {
                    LabeledContent(
                        "Subject distance cap",
                        value: "\(limit.formatted(.number.precision(.fractionLength(1)))) \(preview.unit)")
                }
                Text(
                    "Preview using these settings and saved alignment \(preview.alignmentRunId?.prefix(8) ?? ""). Stereo processing is not rerun."
                )
                .foregroundStyle(.secondary)
                if !preview.isMetric {
                    Text("This alignment is not georeferenced; distances are in scene units, not metres.")
                        .foregroundStyle(.orange)
                }
            } else {
                Text(preview?.unavailableReason ?? "Run alignment to estimate the per-photo depth ranges.")
                    .foregroundStyle(.secondary)
            }
        }
        .font(.caption).textSelection(.enabled)
        .accessibilityIdentifier("settings.depthRange.preview")
        .task(id: requestID) {
            preview = nil
            error = nil
            loading = false
            guard workspace.depthRangeAlignmentRunID != nil else { return }
            loading = true
            do { try await Task.sleep(for: .milliseconds(300)) } catch { return }
            await load()
        }
    }

    private func load() async {
        loading = true
        error = nil
        do {
            let value = try await workspace.estimateDepthRange(settings: settings)
            guard !Task.isCancelled else { return }
            preview = value
            loading = false
        } catch is CancellationError {
        } catch {
            guard !Task.isCancelled else { return }
            self.error = error.localizedDescription
            loading = false
        }
    }
}
