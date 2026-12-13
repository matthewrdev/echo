import EchoMobile
import SwiftUI

struct ModelExportView: View {
    let saved: SavedDesktopReview
    let library: FileReviewLibrary
    @State private var includeMetadata = false
    @State private var groups = Set(EchoGlbMetadataGroup.allCases)
    @State private var metadata: Data?
    @State private var prepared: URL?
    @State private var preparedSelection = ""
    @State private var error: String?

    private var selectionID: String { String(includeMetadata) + groups.map(\.rawValue).sorted().joined() }

    private func groupValues(_ group: EchoGlbMetadataGroup, metadata: Data) -> [String: Any] {
        let values = group.values(in: metadata)
        if values.count == 1, let nested = values.values.first as? [String: Any] { return nested }
        return values
    }

    var body: some View {
        Form {
            Section {
                Toggle("Include Echo metadata", isOn: $includeMetadata)

            }
            if includeMetadata, let metadata {
                ForEach(EchoGlbMetadataGroup.allCases) { group in
                    Section {
                        Toggle(
                            group.rawValue,
                            isOn: Binding(
                                get: { groups.contains(group) },
                                set: { value in
                                    if value { groups.insert(group) } else { groups.remove(group) }
                                }))
                        DisclosureGroup("Values") {
                            let values = groupValues(group, metadata: metadata)
                            ForEach(values.keys.sorted(), id: \.self) { key in
                                SavedSettingRow(
                                    name: key.replacingOccurrences(
                                        of: "([a-z0-9])([A-Z])", with: "$1 $2", options: .regularExpression
                                    ).capitalized,
                                    value: values[key]!)
                            }
                        }
                    }
                }
            }
            Section {
                if let prepared, preparedSelection == selectionID {
                    ShareLink("Share GLB model", item: prepared)
                } else if let error {
                    Text(error).foregroundStyle(.red)
                } else {
                    ProgressView("Preparing GLB…")
                }
            }
        }
        .navigationTitle("Export GLB")
        .task(id: selectionID) {
            prepared = nil
            error = nil
            let selection = selectionID
            let include = includeMetadata
            let selectedGroups = groups
            do {
                if include, metadata == nil {
                    metadata = try await Task.detached {
                        try GlbMetadataDocument.preview(
                            in: Data(contentsOf: saved.modelURL, options: .mappedIfSafe),
                            metadata: EchoGlbMetadata(review: saved.review))
                    }.value
                }
                let output = try await Task.detached {
                    try library.exportModel(saved, includeMetadata: include, metadataGroups: selectedGroups)
                }.value
                try Task.checkCancellation()
                preparedSelection = selection
                prepared = output
            } catch is CancellationError {} catch { self.error = error.localizedDescription }
        }
    }
}
