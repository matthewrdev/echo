import SwiftUI

struct ProjectPhotoSetEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let completion: ([String]) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var selected: Set<String> = []
    @State private var query = ""

    private var photos: [Photo] {
        (workspace.inspection?.project.images ?? []).filter {
            query.isEmpty || $0.name.localizedCaseInsensitiveContains(query)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("New photo set").font(.title2.bold())
            Text("Group existing project images into a named set.").foregroundStyle(.secondary)
            TextField("Set name", text: $name)
            TextField("Search images", text: $query)
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 8) {
                    ForEach(photos) { photo in
                        Toggle(
                            photo.name,
                            isOn: Binding(
                                get: { selected.contains(photo.id) },
                                set: { included in
                                    if included { selected.insert(photo.id) } else { selected.remove(photo.id) }
                                }))
                    }
                }.frame(maxWidth: .infinity, alignment: .leading)
            }
            Text("\(selected.count) images selected").font(.caption).foregroundStyle(.secondary)
            if let error = workspace.errorMessage { Text(error).foregroundStyle(.red).font(.callout) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }
                Button("Add photo set") {
                    let ids = selected.sorted()
                    workspace.createPhotoSet(name: name, imageIDs: ids) {
                        completion(ids)
                        dismiss()
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(!canSave)
            }
        }.padding(24).frame(width: 520, height: 500)
    }

    private var canSave: Bool {
        workspace.canEdit && !selected.isEmpty && !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }
}
