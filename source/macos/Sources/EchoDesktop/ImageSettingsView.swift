import SwiftUI

struct ImageSettingsView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var showsPhotoTrimming = false
    @Environment(\.settingsSearch) private var search

    private var photos: [Photo] { workspace.inspection?.project.images ?? [] }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Toggle("Trim matching images", isOn: $showsPhotoTrimming)
                    .toggleStyle(.checkbox)
                    .accessibilityIdentifier("images.trimming.enabled")
                    .modifier(SettingsSearchTarget(targetID: "trimSimilarPhotos"))
                if showsPhotoTrimming {
                    PhotoTrimmingControls(options: $workspace.photoTrimmingOptions).disabled(!workspace.canEdit)
                    Text(
                        "\(photos.count.formatted()) photos · \(photos.filter(\.enabled).count.formatted()) enabled · \(photos.filter(\.isDiscarded).count.formatted()) discarded"
                    )
                    .font(.callout).monospacedDigit()
                    HStack {
                        Button("Preview trimming", systemImage: "square.on.square") { workspace.previewPhotoTrimming() }
                            .disabled(!workspace.canEdit || photos.filter(\.enabled).count < 2)
                        Button("Apply preview") { workspace.trimSimilarPhotos() }
                            .buttonStyle(.borderedProminent).disabled(!workspace.canApplyPhotoTrimming)
                            .help(
                                "Discard the previewed photos from processing. Original files are kept and can be restored from the Discarded filter."
                            )
                    }
                    if let preview = workspace.photoTrimmingPreview {
                        PhotoTrimmingPreview(
                            plan: preview, options: workspace.photoTrimmingOptions, projectRoot: workspace.root)
                        if preview.revision != workspace.inspection?.project.revision
                            || preview.projectId != workspace.inspection?.project.id
                        {
                            Text("The project changed. Preview again before applying.").foregroundStyle(.secondary)
                        }
                    }
                    if !workspace.canEdit {
                        Text(workspace.status)
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    if workspace.status.hasPrefix("Trimming similar photos")
                        || workspace.status.hasPrefix("Similar photos")
                    {
                        Text(workspace.status).font(.callout)
                            .accessibilityIdentifier("images.trimming.status")
                    }
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading).padding(5)
        }
        .onChange(of: search.focusedKey, initial: true) { _, key in
            let trimmingTargets = [
                "trimSimilarPhotos", "captureLikeness", "trimmingGPS", "trimmingAltitude", "trimmingFrustum",
            ]
            if trimmingTargets.contains(key ?? "") { showsPhotoTrimming = true }
        }
    }
}
