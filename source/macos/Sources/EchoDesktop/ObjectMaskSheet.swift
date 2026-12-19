import SwiftUI

struct ObjectMaskSheet: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let run: RunData
    let apply: ([ExclusionRegion]) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var selected = ""
    @State private var image: NSImage?
    @State private var mask: CGImage?
    @State private var regions: [ExclusionRegion] = []
    @State private var notice = ""
    @State private var working = false

    private var photos: [Photo] { run.snapshot.images.filter { $0.enabled && !$0.isDiscarded } }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("People and vehicles").font(.title2.bold())
            HStack {
                Picker("Source photo", selection: $selected) {
                    ForEach(photos) { photo in Text(photo.name).tag(photo.id) }
                }.disabled(working)
                Button("Detect objects") { detect() }.disabled(working || image == nil)
                if working { ProgressView().controlSize(.small) }
            }
            if let image {
                Image(nsImage: image).resizable().aspectRatio(contentMode: .fit)
                    .overlay {
                        if let mask {
                            Image(decorative: mask, scale: 1).resizable()
                        }
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                Spacer()
            }
            HStack {
                Label("People", systemImage: "circle.fill").foregroundStyle(.red)
                Label("Vehicles", systemImage: "circle.fill").foregroundStyle(.cyan)
                Spacer()
                Text(notice).lineLimit(3)
            }
            Text(
                "Echo uses the cached scene model. Each suggestion needs at least five distinct aligned points inside one detection. Inspect and adjust the boxes before saving because they may also cover background surfaces."
            )
            .font(.caption).foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Add \(regions.count) editable exclusions") {
                    apply(regions)
                    dismiss()
                }.disabled(regions.isEmpty || working)
            }
        }
        .padding(20).frame(width: 700, height: 570)
        .onAppear {
            selected = photos.first { $0.id == workspace.selectedPhotoID }?.id ?? photos.first?.id ?? ""
        }
        .task(id: selected) {
            image = nil
            mask = nil
            regions = []
            notice = ""
            guard let photo = photos.first(where: { $0.id == selected }) else { return }
            let file = URL(fileURLWithPath: workspace.root).appendingPathComponent(photo.source)
            let loaded = await Task.detached { NSImage(contentsOf: file) }.value
            guard !Task.isCancelled else { return }
            image = loaded
            if image == nil { notice = "Original unavailable." }
        }
    }

    private func detect() {
        working = true
        notice = ""
        mask = nil
        regions = []
        let id = selected
        Task {
            defer { working = false }
            do {
                let result = try await workspace.objectMask(run: run.id, photo: id)
                guard id == selected, result.imageId == id, let overlay = result.mask.overlay() else {
                    notice = "Could not display this mask."
                    return
                }
                mask = overlay
                regions = result.exclusionRegions.filter(\.isValid)
                if regions.isEmpty { notice = "No detection had enough aligned points for a box." }
            } catch {
                notice = error.localizedDescription
            }
        }
    }
}
