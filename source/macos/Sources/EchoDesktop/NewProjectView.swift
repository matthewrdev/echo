import SwiftUI

struct NewProjectView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let request: NewProjectRequest
    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var directory: URL?
    @State private var error: String?
    @FocusState private var focused: Bool

    init(workspace: WorkspaceViewModel, request: NewProjectRequest) {
        self.workspace = workspace
        self.request = request
        _name = State(initialValue: request.suggestedName)
        _directory = State(initialValue: workspace.quickStartDirectory)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("New Project").font(.title2.bold())
            TextField("Project name", text: $name).focused($focused).onSubmit { create() }
            VStack(alignment: .leading, spacing: 8) {
                Text("Save in").font(.headline)
                HStack {
                    Text(directory?.path ?? "Choose a project location")
                        .font(.callout).foregroundStyle(.secondary)
                        .lineLimit(2).truncationMode(.middle).help(directory?.path ?? "")
                    Spacer()
                    Button("Choose Folder…") { chooseDirectory() }
                }
                if let directory {
                    if directory == workspace.quickStartDirectory {
                        Text("Your quick-start location").font(.caption).foregroundStyle(.secondary)
                    } else {
                        Button("Use as Quick-Start Location") { workspace.setQuickStartDirectory(directory) }
                    }
                }
            }
            if !request.photoFolders.isEmpty {
                Text("Photos will be imported from:").font(.headline)
                ScrollView {
                    VStack(alignment: .leading, spacing: 4) {
                        ForEach(request.photoFolders, id: \.self) { folder in
                            Text(folder.path).font(.caption).textSelection(.enabled)
                        }
                    }.frame(maxWidth: .infinity, alignment: .leading)
                }.frame(maxHeight: 100)
            }
            if let error { Text(error).font(.callout).foregroundStyle(.red) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Create Project") { create() }.keyboardShortcut(.defaultAction)
                    .disabled(directory == nil || name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }.padding(24).frame(width: 500)
            .onAppear { focused = true }
    }

    private func chooseDirectory() {
        let panel = NSOpenPanel()
        panel.title = "Choose where to save your project"
        panel.prompt = "Choose"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.directoryURL = directory ?? workspace.fileDialogLocations.startingDirectory(for: .newProject)
        guard panel.runModal() == .OK, let selected = panel.url else { return }
        directory = selected
        error = nil
    }

    private func create() {
        guard let directory else { return }
        do {
            try workspace.createProject(request, name: name, at: directory)
        } catch {
            self.error = error.localizedDescription
        }
    }
}
