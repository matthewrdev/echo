import SwiftUI

struct ImagesView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var collapsed: Set<String> = []
    @State private var gridColumnCount = 1
    @State private var selection = PhotoGridSelection()
    @State private var renamingSet: PhotoGroup?
    @State private var removingSet: PhotoGroup?
    @State private var confirmingRemoval = false
    @FocusState private var gridFocused: Bool
    @AppStorage("images.tileWidth") private var tileWidth = 190.0

    private var photos: [Photo] { workspace.inspection?.project.images ?? [] }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            filters
            if workspace.imagesViewMode == .map {
                PhotoMapView(workspace: workspace)
            } else {
                tiles
            }
            if selectedPhotos.count > 1 {
                Divider()
                bulkActions(selectedPhotos)
            } else if let photo = workspace.selectedPhoto {
                Divider()
                selectionDetails(photo)
            }
        }
        .padding(18).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .onChange(of: workspace.query) { clearGridSelection() }
        .onChange(of: workspace.selectedSet) { clearGridSelection() }
        .onChange(of: workspace.locationFilter) { clearGridSelection() }
        .onChange(of: workspace.imagesViewMode) { selection = PhotoGridSelection() }
        .onChange(of: collapsed) { clearGridSelection() }
        .onChange(of: workspace.selectedPhotoID) {
            if workspace.selectedPhotoID != selection.focus?.photoID { selection = PhotoGridSelection() }
        }
        .sheet(item: $renamingSet) { group in
            RenamePhotoSetView(name: group.name, workspace: workspace) { newName in
                if collapsed.remove(group.name) != nil { collapsed.insert(newName) }
                clearGridSelection()
            }
        }
        .alert("Remove image set ‘\(removingSet?.name ?? "")’?", isPresented: $confirmingRemoval) {
            Button("Cancel", role: .cancel) { removingSet = nil }
            Button("Remove set", role: .destructive) {
                guard let group = removingSet else { return }
                removingSet = nil
                Task {
                    do {
                        try await workspace.removePhotoSet(group.name)
                        collapsed.remove(group.name)
                        clearGridSelection()
                    } catch {
                        workspace.errorMessage = error.localizedDescription
                    }
                }
            }
        } message: {
            Text(
                "All photos stay in the project and on disk. Photos without another set move to Ungrouped. Filters using this set will no longer match its photos. Saved runs are kept."
            )
        }
    }

    private var tiles: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text(
                    "\(workspace.filteredPhotos.count.formatted()) of \(photos.count.formatted()) images · \(photos.filter(\.enabled).count.formatted()) enabled"
                )
                .font(.caption).foregroundStyle(.secondary)
                Spacer()
                Image(systemName: "square.grid.2x2").foregroundStyle(.secondary)
                Slider(value: $tileWidth, in: 150...300)
                    .frame(width: 100).accessibilityLabel("Image tile size").help("Image tile size")
            }
            if photos.isEmpty {
                ContentUnavailableView {
                    Label("Add images to your project", systemImage: "photo.on.rectangle.angled")
                } description: {
                    Text("Import a folder of photographs to begin reconstruction.")
                } actions: {
                    Button("Import photos") { workspace.importPhotos() }.disabled(!workspace.canEdit)
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if workspace.filteredPhotos.isEmpty {
                ContentUnavailableView {
                    Label("No matching images", systemImage: "magnifyingglass")
                } description: {
                    Text("Try another name, camera, set or filter.")
                } actions: {
                    Button("Clear filters") {
                        workspace.query = ""
                        workspace.selectedSet = "All sets"
                        workspace.locationFilter = "All images"
                    }
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                photoGrid
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var photoGrid: some View {
        let batch = selectedPhotos
        return ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 20) {
                    ForEach(workspace.photoGroups) { group in
                        DisclosureGroup(
                            isExpanded: Binding(
                                get: { !collapsed.contains(group.name) },
                                set: { expanded in
                                    if expanded {
                                        collapsed.remove(group.name)
                                    } else {
                                        collapsed.insert(group.name)
                                    }
                                })
                        ) {
                            LazyVGrid(columns: [GridItem(.adaptive(minimum: tileWidth), spacing: 14)], spacing: 14) {
                                ForEach(group.photos) { photo in
                                    let id = PhotoTileIdentifier(group: group.name, photoID: photo.id)
                                    PhotoTile(
                                        photo: photo, workspace: workspace,
                                        selectedPhotos: selection.ids.contains(photo.id) ? batch : [],
                                        extendSelection: { selectTile(id, extending: true) },
                                        toggleSelection: { selectTile(id, toggling: true) }
                                    ) { selectTile(id) }
                                    .id(id)
                                }
                            }
                            .background {
                                GeometryReader { geometry in
                                    let columns = max(1, Int((geometry.size.width + 14) / (tileWidth + 14)))
                                    Color.clear.onChange(of: columns, initial: true) { _, count in
                                        gridColumnCount = count
                                    }
                                }
                            }
                            .padding(.top, 8)
                        } label: {
                            Text("\(group.name) · \(group.photos.count.formatted())")
                                .font(.subheadline.weight(.semibold))
                                .contextMenu {
                                    let ungrouped = group.photos.filter { $0.sets.isEmpty }
                                    if !ungrouped.isEmpty {
                                        Button("Delete Ungrouped Photos (\(ungrouped.count))…", role: .destructive) {
                                            workspace.deletePhotos(ungrouped)
                                        }.disabled(!workspace.canEdit)
                                    }
                                    if group.photos.contains(where: { $0.sets.contains(group.name) }) {
                                        Button("Rename set…", systemImage: "pencil") { renamingSet = group }
                                            .disabled(!workspace.canEdit)
                                        Button("Remove set…", role: .destructive) {
                                            removingSet = group
                                            confirmingRemoval = true
                                        }.disabled(!workspace.canEdit)
                                    }
                                }
                        }
                    }
                }.padding(2)
            }
            .focusable()
            .focused($gridFocused)
            .onKeyPress(keys: [.upArrow, .downArrow, .leftArrow, .rightArrow]) { press in
                guard press.modifiers.intersection([.command, .control, .option]).isEmpty else {
                    return .ignored
                }
                let rows = navigationRows
                let current =
                    rows.joined().first {
                        $0 == selection.focus && $0.photoID == workspace.selectedPhotoID
                    } ?? rows.joined().first { $0.photoID == workspace.selectedPhotoID }
                guard let next = SelectionNavigation().destination(in: rows, from: current, key: press.key) else {
                    return .ignored
                }
                selectTile(next, extending: press.modifiers.contains(.shift))
                proxy.scrollTo(next)
                return .handled
            }
        }
    }

    private var navigationRows: [[PhotoTileIdentifier]] {
        workspace.photoGroups.filter { !collapsed.contains($0.name) }.flatMap { group in
            return stride(from: 0, to: group.photos.count, by: gridColumnCount).map { start in
                group.photos[start..<min(start + gridColumnCount, group.photos.count)].map {
                    PhotoTileIdentifier(group: group.name, photoID: $0.id)
                }
            }
        }
    }

    private var selectedPhotos: [Photo] {
        guard selection.ids.count > 1, workspace.imagesViewMode != .map else { return [] }
        return workspace.filteredPhotos.filter { selection.ids.contains($0.id) }
    }

    private func clearGridSelection() {
        if selection.focus != nil { workspace.selectedPhotoID = nil }
        selection = PhotoGridSelection()
    }

    private func selectTile(_ id: PhotoTileIdentifier, extending: Bool = false, toggling: Bool = false) {
        gridFocused = true
        if extending {
            selection.extend(to: id, in: Array(navigationRows.joined()))
        } else if toggling {
            selection.toggle(id, in: Array(navigationRows.joined()))
        } else {
            selection.select(id)
        }
        workspace.selectedPhotoID = selection.focus?.photoID
    }

    private func bulkActions(_ photos: [Photo]) -> some View {
        HStack {
            Text("\(photos.count.formatted()) photos selected").font(.caption)
            Spacer()
            Button("Exclude from processing") { workspace.excludePhotos(photos) }
                .disabled(!workspace.canEdit || !photos.contains(where: \.enabled))
            Button("Delete photos…", role: .destructive) { workspace.deletePhotos(photos) }
                .disabled(!workspace.canEdit)
            Button("Clear selection") { clearGridSelection() }
        }.controlSize(.small)
    }

    private var filters: some View {
        HStack(spacing: 12) {
            TextField("Search name or camera", text: $workspace.query).textFieldStyle(.roundedBorder)
                .accessibilityLabel("Search images")
            Picker("Set", selection: $workspace.selectedSet) {
                ForEach(workspace.sets, id: \.self) { Text($0) }
            }.labelsHidden().frame(maxWidth: 180).help("Filter by image set")
            Picker("Filter", selection: $workspace.locationFilter) {
                ForEach(["All images", "Discarded", "GPS present", "No GPS", "Unplaced", "Disabled"], id: \.self) {
                    Text($0)
                }
            }.labelsHidden().frame(width: 140).help("Filter images")
        }
    }

    private func selectionDetails(_ photo: Photo) -> some View {
        HStack(spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Text(photo.name).font(.caption.weight(.semibold)).lineLimit(1).truncationMode(.middle)
                if photo.isDiscarded {
                    Text("Discarded · restore to include in processing").font(.caption2).foregroundStyle(.secondary)
                } else {
                    Text("\(photo.camera) · \(photo.width) × \(photo.height)").font(.caption2).foregroundStyle(
                        .secondary)
                }
            }
            Spacer(minLength: 0)
            Toggle(
                "Use in processing",
                isOn: Binding(get: { photo.enabled }, set: { workspace.setEnabled(photo, enabled: $0) })
            ).disabled(!workspace.canEdit)
            Button("Open photograph & metadata", systemImage: "info.circle") { workspace.sheet = .photo }
                .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).help("Open photograph & metadata")
            Button("Delete photo…", systemImage: "trash", role: .destructive) { workspace.deletePhotos([photo]) }
                .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).help("Delete from the project dataset")
                .disabled(!workspace.canEdit)
            Button("Clear photo selection", systemImage: "xmark") { workspace.selectedPhotoID = nil }
                .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).help("Clear photo selection")
        }.controlSize(.small)
    }
}
