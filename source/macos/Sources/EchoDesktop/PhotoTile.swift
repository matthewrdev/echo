import SwiftUI

struct PhotoTile: View {
    let photo: Photo
    @ObservedObject var workspace: WorkspaceViewModel
    var regionIncluded: Bool? = nil
    var regionMap: (() -> Void)? = nil
    var selectedPhotos: [Photo] = []
    var extendSelection: (() -> Void)?
    var toggleSelection: (() -> Void)?
    let selection: () -> Void
    @State private var thumbnail: NSImage?

    private var selected: Bool { !selectedPhotos.isEmpty || workspace.selectedPhotoID == photo.id }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Rectangle().fill(.quaternary)
                .aspectRatio(4 / 3, contentMode: .fit)
                .overlay {
                    if let thumbnail {
                        Image(nsImage: thumbnail).resizable().scaledToFit()
                    } else {
                        Image(systemName: "photo").font(.largeTitle).foregroundStyle(.tertiary)
                    }
                }
                .overlay(alignment: .topTrailing) {
                    if let regionIncluded {
                        Text(regionIncluded ? "Included" : "Excluded")
                            .foregroundStyle(regionIncluded ? Color.mint : Color.red)
                            .font(.caption.bold()).padding(5).background(.black.opacity(0.75), in: Capsule()).padding(8)
                    } else if photo.isDiscarded || !photo.enabled {
                        Label(photo.isDiscarded ? "Discarded" : "Excluded", systemImage: "archivebox")
                            .font(.caption2).padding(5).background(.regularMaterial, in: Capsule()).padding(8)
                    }
                }
                .clipped()
            VStack(alignment: .leading, spacing: 5) {
                Text(photo.name).font(.caption.weight(.medium)).lineLimit(1).truncationMode(.middle)
                HStack {
                    Text(photo.camera).lineLimit(1)
                    Spacer(minLength: 2)
                    if photo.gps != nil { Image(systemName: "location.fill").help("GPS present") }
                    Text("\(photo.width) × \(photo.height)").lineLimit(1).minimumScaleFactor(0.8)
                }.font(.caption2).foregroundStyle(.secondary)
            }.padding(10)
        }
        .background(selected ? Color.accentColor.opacity(0.12) : Color(nsColor: .controlBackgroundColor))
        .clipShape(RoundedRectangle(cornerRadius: 8))
        .overlay {
            RoundedRectangle(cornerRadius: 8)
                .strokeBorder(selected ? Color.accentColor : Color.primary.opacity(0.1), lineWidth: selected ? 2 : 1)
        }
        .contentShape(Rectangle())
        .onTapGesture(count: 2, perform: openPhoto)
        .onTapGesture(perform: selection)
        .highPriorityGesture(TapGesture().modifiers(.shift).onEnded { (extendSelection ?? selection)() })
        .highPriorityGesture(TapGesture().modifiers(.command).onEnded { (toggleSelection ?? selection)() })
        .help(photo.hoverSummary)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(
            "\(photo.name), \(photo.camera), \(photo.isDiscarded ? "Discarded" : photo.enabled ? "Enabled" : "Excluded")"
        )
        .accessibilityAddTraits(selected ? [.isButton, .isSelected] : .isButton)
        .accessibilityAction { selection() }
        .accessibilityAction(named: "Open photograph & metadata", openPhoto)
        .contextMenu {
            Button("Open photograph & metadata", action: openPhoto)
            Button("Show on map") {
                if let regionMap { regionMap() } else { workspace.openMap(for: photo) }
            }.disabled(photo.gps == nil)
            if regionIncluded != nil {
                RegionExclusionButton(workspace: workspace, photos: selectedPhotos.isEmpty ? [photo] : selectedPhotos)
            } else if selectedPhotos.count > 1 {
                Button("Exclude \(selectedPhotos.count) photos from processing") {
                    workspace.excludePhotos(selectedPhotos)
                }
                .disabled(!workspace.canEdit || !selectedPhotos.contains(where: \.enabled))
                Button("Delete \(selectedPhotos.count) photos…", role: .destructive) {
                    workspace.deletePhotos(selectedPhotos)
                }
                .disabled(!workspace.canEdit)
            } else {
                Button(
                    photo.isDiscarded
                        ? "Restore photo" : photo.enabled ? "Exclude from processing" : "Include in processing"
                ) {
                    workspace.setEnabled(photo, enabled: !photo.enabled)
                }.disabled(!workspace.canEdit)
                Button("Delete photo…", role: .destructive) { workspace.deletePhotos([photo]) }
                    .disabled(!workspace.canEdit)
            }
        }
        .task(id: workspace.root + photo.preview) {
            thumbnail = nil
            let path = URL(fileURLWithPath: workspace.root).appendingPathComponent(photo.preview)
            let loaded = await Task.detached(priority: .utility) { NSImage(contentsOf: path) }.value
            guard !Task.isCancelled else { return }
            thumbnail = loaded
        }
    }

    private func openPhoto() {
        selection()
        workspace.sheet = .photo
    }
}
