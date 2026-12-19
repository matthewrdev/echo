import SwiftUI

struct CloneProjectView: View {
    let project: RecentProject
    @ObservedObject var workspace: WorkspaceViewModel
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var selection = ProjectCloneSelection()
    @State private var loading = true
    @State private var inventoryLoaded = false
    @State private var copying = false
    @State private var error: String?
    @FocusState private var focused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Clone Project").font(.title2.bold())
            Text("Copy “\(project.name)” with a new name.").foregroundStyle(.secondary)
            TextField("New project name", text: $name).focused($focused)
                .accessibilityIdentifier("project.clone.name")
            Text("New folder: \(destinationPath)")
                .font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
            Text("Photos and settings are always copied. Choose the generated results to include.")
                .font(.callout)
            HStack {
                Text("Artifacts").font(.headline)
                Spacer()
                Button("Archive exports") { selection.selected = selection.exports }
                    .disabled(selection.exports.isEmpty)
                    .help(
                        "Include all exported results and their required dependencies alongside originals and settings."
                    )
                Button("All") { selection.selected = Set(selection.artifacts.map(\.path)) }
                Button("None") { selection.selected = [] }
            }
            if loading {
                ProgressView("Reading saved artifacts…").frame(maxWidth: .infinity, minHeight: 180)
            } else if !inventoryLoaded {
                Button("Retry loading artifacts") { Task { await load() } }
            } else if selection.artifacts.isEmpty {
                Text("No generated artifacts. The copy will contain photos and settings.")
                    .foregroundStyle(.secondary).frame(maxWidth: .infinity, minHeight: 100)
            } else {
                artifactList
                Text(
                    "\(selection.included.count) artifacts · \(ByteCountFormatter.string(fromByteCount: selection.bytes, countStyle: .file))"
                ).font(.caption)
            }
            Text(
                "Required supporting artifacts are included automatically. Saved runs keep the selected results; temporary work, logs and live previews are not copied."
            ).font(.caption).foregroundStyle(.secondary)
            if let error { Text(error).foregroundStyle(.red).font(.callout).textSelection(.enabled) }
            HStack {
                if copying { ProgressView("Copying project…").controlSize(.small) }
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction).disabled(copying)
                Button("Clone") { clone() }.keyboardShortcut(.defaultAction).disabled(!canClone)
                    .accessibilityIdentifier("project.clone.confirm")
            }
        }.padding(24).frame(width: 580)
            .disabled(copying)
            .interactiveDismissDisabled(copying)
            .task { await load() }
            .onAppear { focused = true }
    }

    private var artifactList: some View {
        let included = selection.included
        return List {
            ForEach(Array(Set(selection.artifacts.map(\.stage))).sorted(), id: \.self) { stage in
                let items = selection.artifacts.filter { $0.stage == stage }
                DisclosureGroup {
                    ForEach(items) { item in
                        Toggle(
                            isOn: Binding(
                                get: { included.contains(item.path) },
                                set: { enabled in
                                    if enabled {
                                        selection.selected.insert(item.path)
                                    } else {
                                        selection.selected.remove(item.path)
                                    }
                                }
                            )
                        ) {
                            HStack {
                                Text(URL(fileURLWithPath: item.path).lastPathComponent.prefix(16)).monospaced()
                                Spacer()
                                Text(ByteCountFormatter.string(fromByteCount: item.bytes, countStyle: .file))
                                    .foregroundStyle(.secondary)
                                if included.contains(item.path), !selection.selected.contains(item.path) {
                                    Text("Required").font(.caption).foregroundStyle(.secondary)
                                }
                            }.help(item.path)
                        }
                        .disabled(included.contains(item.path) && !selection.selected.contains(item.path))
                    }
                } label: {
                    Toggle(
                        "\(stage.capitalized) (\(items.count))",
                        isOn: Binding(
                            get: { items.allSatisfy { included.contains($0.path) } },
                            set: { enabled in
                                let paths = Set(items.map(\.path))
                                if enabled {
                                    selection.selected.formUnion(paths)
                                } else {
                                    selection.selected.subtract(paths)
                                }
                            }
                        ))
                }
            }
        }.frame(height: 240)
    }

    private var trimmedName: String { name.trimmingCharacters(in: .whitespacesAndNewlines) }

    private var canClone: Bool {
        let validName = !trimmedName.isEmpty && trimmedName.caseInsensitiveCompare(project.name) != .orderedSame
        let ready = inventoryLoaded && !loading && !copying
        return validName && ready
    }

    private var destinationPath: String {
        let current = ProjectFileLocation.root(URL(fileURLWithPath: project.path))
        let folder = trimmedName.lowercased().hasSuffix(".echo") ? String(trimmedName.dropLast(5)) : trimmedName
        return current.deletingLastPathComponent().appendingPathComponent(folder).path
    }

    private func load() async {
        loading = true
        error = nil
        defer { loading = false }
        do {
            let inventory = try await workspace.cloneArtifacts(project)
            selection.artifacts = inventory.artifacts
            selection.selected = Set(inventory.artifacts.map(\.path))
            inventoryLoaded = true
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func clone() {
        guard canClone else { return }
        copying = true
        error = nil
        Task {
            do {
                try await workspace.cloneRecent(project, name: trimmedName, artifacts: selection.selected.sorted())
                dismiss()
            } catch {
                self.error = error.localizedDescription
                copying = false
            }
        }
    }
}
