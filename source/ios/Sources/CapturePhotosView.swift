import EchoMobile
import SwiftUI

struct CapturePhotosView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    let photos: [URL]
    @Binding var selecting: Bool
    @State private var selected: Set<URL> = []
    @State private var detail: URL?
    @State private var groups = CapturePhotoGroups()
    @State private var collapsed: Set<String?> = []
    @State private var editingName = false
    @State private var name = ""
    @State private var renaming: CapturePhotoGroup?
    @State private var confirmingDeletion = false
    @State private var error: String?

    var body: some View {
        let sections = groups.sections(for: photos)
        ScrollView {
            if photos.isEmpty {
                ContentUnavailableView(
                    "No photographs", systemImage: "photo",
                    description: Text("Tap the camera to take a photo or choose an import source."))
            }
            LazyVStack(spacing: 18) {
                ForEach(sections) { section in
                    photoSection(section)
                }
            }.padding()
        }
        .safeAreaInset(edge: .top) {
            if selecting {
                selectionBar(sections)
            } else if model.importing {
                ProgressView("Importing photographs…").font(.caption).padding(8)
            }
        }
        .navigationDestination(item: $detail) { photo in
            PhotoDetailView(url: photo, onDelete: { model.removePhotos([photo], from: project) })
        }
        .onAppear { loadGroups() }
        .onChange(of: model.revision) { _, _ in loadGroups() }
        .onChange(of: model.importing) { _, busy in if !busy { loadGroups() } }
        .onChange(of: photos) { _, available in
            selected.formIntersection(available)
            if available.isEmpty { selecting = false }
        }
        .onChange(of: selecting) { _, active in if !active { selected.removeAll() } }
        .alert(renaming == nil ? "New group" : "Rename group", isPresented: $editingName) {
            TextField("Group name", text: $name)
            Button("Save") { saveName() }
                .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            Button("Cancel", role: .cancel) {}
        }
        .alert(
            "Delete \(selected.count) \(selected.count == 1 ? "photo" : "photos")?", isPresented: $confirmingDeletion
        ) {
            Button("Delete", role: .destructive) {
                error = model.removePhotos(selected, from: project)
                if error == nil { selecting = false }
            }.accessibilityIdentifier("confirm-delete-photo")
            Button("Cancel", role: .cancel) {}
        } message: {
            Text(
                "This removes the selected originals from this capture and all its groups. Saved processing runs remain available."
            )
        }
        .alert("Could not update photos", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } }))
        {
            Button("OK") { error = nil }
        } message: {
            Text(error ?? "")
        }
    }

    private func photoSection(_ section: CapturePhotoGroup) -> some View {
        VStack(spacing: 8) {
            HStack {
                Button {
                    if !collapsed.insert(section.id).inserted { collapsed.remove(section.id) }
                } label: {
                    HStack {
                        Image(systemName: collapsed.contains(section.id) ? "chevron.right" : "chevron.down")
                        Text(section.name ?? "Ungrouped").font(.headline)
                        Text("\(section.photos.count) \(section.photos.count == 1 ? "photograph" : "photographs")")
                            .font(.subheadline).foregroundStyle(.secondary)
                        Spacer()
                    }.frame(minHeight: 44).contentShape(Rectangle())
                }.buttonStyle(.plain)
                if selecting {
                    let all = selected.isSuperset(of: section.photos)
                    Button(all ? "Deselect all" : "Select all") {
                        if all { selected.subtract(section.photos) } else { selected.formUnion(section.photos) }
                    }.font(.subheadline)
                } else if let title = section.name {
                    Menu {
                        Button("Rename group", systemImage: "pencil") {
                            renaming = section
                            name = title
                            editingName = true
                        }
                        Button("Ungroup photos", systemImage: "folder.badge.minus") {
                            update { $0.remove(Set(section.photos), from: title) }
                        }
                    } label: {
                        Label("Group actions", systemImage: "ellipsis.circle").labelStyle(.iconOnly)
                    }.disabled(!model.canManageProjects)
                }
            }
            if !collapsed.contains(section.id) {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 100))], spacing: 8) {
                    ForEach(section.photos, id: \.self) { photo in
                        tile(photo)
                    }
                }
            }
        }
    }

    private func tile(_ photo: URL) -> some View {
        let checked = selecting && selected.contains(photo)
        return CaptureThumbnail(url: photo)
            .overlay(alignment: .bottomTrailing) {
                if selecting {
                    Image(systemName: checked ? "checkmark.circle.fill" : "circle")
                        .font(.title2).foregroundStyle(.white, Color.accentColor)
                        .background(checked ? Color.accentColor : Color.black.opacity(0.35), in: Circle())
                        .padding(6)
                }
            }
            .contentShape(Rectangle())
            .gesture(
                LongPressGesture().exclusively(before: TapGesture()).onEnded { result in
                    switch result {
                    case .first:
                        guard model.canManageProjects else { return }
                        selecting = true
                        selected.insert(photo)
                    case .second: activate(photo)
                    }
                }
            )
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(selecting ? "Select photograph" : "View photograph")
            .accessibilityIdentifier("capture-photo-detail")
            .accessibilityAddTraits(checked ? [.isButton, .isSelected] : .isButton)
            .accessibilityAction { activate(photo) }
    }

    private func activate(_ photo: URL) {
        if !selecting { detail = photo } else if !selected.insert(photo).inserted { selected.remove(photo) }
    }

    private func selectionBar(_ sections: [CapturePhotoGroup]) -> some View {
        HStack(spacing: 20) {
            Text("\(selected.count) selected").font(.headline)
            Spacer()
            Menu {
                Button("New group", systemImage: "folder.badge.plus") {
                    renaming = nil
                    name = ""
                    editingName = true
                }
                ForEach(sections.compactMap(\.name), id: \.self) { title in
                    Button(title) { update { $0.include(selected, in: title) } }
                }
                Button("Ungroup selected photos") { update { $0.remove(selected) } }
            } label: {
                Label("Add to group", systemImage: "folder.badge.plus")
            }
            Button("Delete photos", systemImage: "trash", role: .destructive) { confirmingDeletion = true }
        }
        .labelStyle(.iconOnly).disabled(selected.isEmpty || !model.canManageProjects)
        .padding(.horizontal).frame(minHeight: 48).background(.bar)
    }

    private func loadGroups() {
        do { groups = try model.library.photoGroups(in: project) } catch { self.error = error.localizedDescription }
    }

    private func saveName() {
        update { current in
            if let renaming, let old = renaming.name {
                let members = Set(renaming.photos)
                current.remove(members, from: old)
                current.include(members, in: name)
            } else {
                current.include(selected, in: name)
            }
        }
    }

    private func update(_ change: (inout CapturePhotoGroups) -> Void) {
        guard model.canManageProjects else { return }
        do {
            var current = try model.library.photoGroups(in: project)
            change(&current)
            try model.library.savePhotoGroups(current, in: project)
            groups = current
            selecting = false
        } catch { self.error = error.localizedDescription }
    }
}
