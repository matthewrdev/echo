import SwiftUI

struct NewProjectView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var request: NewProjectRequest
    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var directory: URL?
    @State private var error: String?
    @FocusState private var focused: Bool

    init(workspace: WorkspaceViewModel, request: NewProjectRequest) {
        self.workspace = workspace
        _request = State(initialValue: request)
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
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("Image sets").font(.headline)
                    Spacer()
                    Button("Add Folders…", systemImage: "plus") { choosePhotoFolders() }
                        .accessibilityIdentifier("newProject.addImageSets")
                }
                if request.imageSets.isEmpty {
                    Text("Add one or more photo folders and name each set. You can also add images later.")
                        .font(.callout).foregroundStyle(.secondary)
                } else {
                    ScrollView {
                        VStack(alignment: .leading, spacing: 12) {
                            ForEach($request.imageSets) { $entry in
                                HStack(alignment: .top, spacing: 12) {
                                    VStack(alignment: .leading, spacing: 4) {
                                        TextField("Image set name", text: $entry.setName)
                                            .textFieldStyle(.roundedBorder)
                                            .accessibilityIdentifier("newProject.imageSetName.\(entry.id)")
                                        Label(entry.directory.path, systemImage: "folder")
                                            .font(.caption).foregroundStyle(.secondary)
                                            .lineLimit(2).truncationMode(.middle).help(entry.directory.path)
                                    }
                                    Button {
                                        request.imageSets.removeAll { $0.id == entry.id }
                                        error = nil
                                    } label: {
                                        Image(systemName: "minus.circle")
                                    }
                                    .buttonStyle(.borderless).help("Remove image set")
                                    .accessibilityLabel("Remove \(entry.setName)")
                                }
                            }
                        }.padding(4)
                    }.frame(height: min(CGFloat(request.imageSets.count) * 76, 228))
                    Text("Photos will be imported into these sets when you create the project.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            VStack(alignment: .leading, spacing: 6) {
                Toggle(isOn: $request.importFromPhone) {
                    Label("Import from iPhone", systemImage: "qrcode.viewfinder")
                }
                .toggleStyle(.checkbox)
                .accessibilityIdentifier("newProject.importFromPhone")
                if request.importFromPhone {
                    Text(
                        "After creation, scan the QR code in Echo on your iPhone to add the capture’s original photos as a new image set."
                    )
                    .font(.callout).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                }
            }
            if let error { Text(error).font(.callout).foregroundStyle(.red) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button(request.importFromPhone ? "Create & Show QR Code" : "Create Project") { create() }
                    .keyboardShortcut(.defaultAction)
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

    private func choosePhotoFolders() {
        let panel = NSOpenPanel()
        panel.title = "Add image sets from photo folders"
        panel.prompt = "Add Folders"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = true
        guard workspace.fileDialogLocations.choose(panel, for: .importPhotos) != nil else { return }
        do {
            try request.addPhotoFolders(panel.urls)
            error = nil
        } catch {
            self.error = error.localizedDescription
        }
    }
}
