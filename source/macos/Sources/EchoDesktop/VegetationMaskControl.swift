import SwiftUI

struct VegetationMaskControl: View {
    let run: RunData
    let root: URL
    @Binding var regions: [ExclusionRegion]
    @Binding var selectedID: String?
    @State private var request: UUID?
    @State private var message: String?
    @State private var added: Set<String> = []

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            if !added.isEmpty {
                Button("Remove suggested masks") {
                    regions.removeAll { added.contains($0.id) }
                    if let selectedID, added.contains(selectedID) { self.selectedID = regions.first?.id }
                    added = []
                    message = nil
                }
            } else if request != nil {
                ProgressView("Finding vegetation…").controlSize(.small)
            } else {
                Button("Suggest vegetation masks", systemImage: "leaf") {
                    request = UUID()
                }
                .help("Suggest up to 16 editable exclusions using vegetation confirmed from multiple views.")
            }
            if let message { Text(message).font(.caption).foregroundStyle(.secondary) }
        }
        .task(id: request) {
            guard request != nil else { return }
            defer { request = nil }
            do {
                let boxes = try await VegetationMaskSuggestions().load(run: run, root: root)
                try Task.checkCancellation()
                let fresh = boxes.filter { box in
                    !regions.contains { existing in
                        var candidate = box
                        candidate.id = existing.id
                        candidate.enabled = existing.enabled
                        return candidate == existing
                    }
                }
                if let first = fresh.first {
                    regions.append(contentsOf: fresh)
                    selectedID = first.id
                    added = Set(fresh.map(\.id))
                    message = "Review \(fresh.count) proposed boxes before saving. Each excludes everything inside it."
                } else {
                    message = "No additional blocks with at least four vegetation cells and no conflicting labels."
                }
            } catch {
                if !Task.isCancelled { message = error.localizedDescription }
            }
        }
    }
}
