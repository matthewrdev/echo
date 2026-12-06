import SwiftUI

struct GettingStartedView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let showWirelessDroneImport: () -> Void
    let droneImport: DroneImportViewModel
    @State private var renamingProject: RecentProject?
    @State private var cloningProject: RecentProject?
    @State private var search = ""

    private var projects: [RecentProject] {
        let query = search.trimmingCharacters(in: .whitespacesAndNewlines)
        return workspace.recentProjects.filter {
            query.isEmpty || $0.name.localizedStandardContains(query) || $0.path.localizedStandardContains(query)
        }
    }

    var body: some View {
        HStack(alignment: .top, spacing: 50) {
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    Image(nsImage: NSApplication.shared.applicationIconImage)
                        .resizable().frame(width: 100, height: 100)
                    Text("Echo").font(.system(size: 42, weight: .bold))
                    Text("Build a 3D scene from your photographs.")
                        .font(.title3).foregroundStyle(.secondary)
                    Text(
                        "Create a project, import a photo folder, then process and inspect each stage. Completed work is saved so you can return later."
                    )
                    .font(.callout).foregroundStyle(.secondary)
                    Button {
                        workspace.createProject()
                    } label: {
                        Label("New Project…", systemImage: "folder.badge.plus").frame(maxWidth: .infinity)
                    }.buttonStyle(.borderedProminent).controlSize(.large).keyboardShortcut("n")
                    Button {
                        workspace.openProject()
                    } label: {
                        Label("Open Project…", systemImage: "folder").frame(maxWidth: .infinity)
                    }.controlSize(.large).keyboardShortcut("o")
                    Text("Open the .echo file inside your project folder.")
                        .font(.caption).foregroundStyle(.secondary)
                    Text("Or drop a photo folder anywhere here to start a project.")
                        .font(.caption).foregroundStyle(.secondary)
                    VStack(alignment: .leading, spacing: 6) {
                        Text("Quick-start location").font(.headline)
                        if let directory = workspace.quickStartDirectory {
                            Text(directory.path).font(.caption).foregroundStyle(.secondary)
                                .lineLimit(2).truncationMode(.middle).help(directory.path)
                            HStack {
                                Button("Change…") { workspace.chooseQuickStartDirectory() }
                                Button("Clear") { workspace.setQuickStartDirectory(nil) }
                            }
                        } else {
                            Button("Choose Folder…") { workspace.chooseQuickStartDirectory() }
                            Text("Save new projects here by entering a name.")
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    DroneImportEntryPoint(model: droneImport, workspace: workspace)
                    Button("Import from DJI over Wi-Fi…", systemImage: "wifi", action: showWirelessDroneImport)
                        .controlSize(.large)
                    if workspace.busy {
                        ProgressView(workspace.status).controlSize(.small)
                    }
                    if workspace.openingProject {
                        ProgressView("Opening project…").controlSize(.small)
                    }
                    if let error = workspace.openingError {
                        Label(error, systemImage: "exclamationmark.triangle")
                            .font(.callout).foregroundStyle(.red).textSelection(.enabled)
                    }
                }.frame(maxWidth: .infinity, alignment: .leading)
            }.frame(width: 310).disabled(workspace.openingProject || workspace.busy)
            VStack(alignment: .leading, spacing: 16) {
                HStack {
                    Text("Recent Projects").font(.title2.bold())
                    Spacer()
                    Text("\(workspace.recentProjects.count)").foregroundStyle(.secondary)
                }
                if workspace.recentProjects.isEmpty {
                    ContentUnavailableView(
                        "Your projects will appear here", systemImage: "clock.arrow.circlepath",
                        description: Text("Open or create a project to add it to this list.")
                    )
                    .frame(height: 260)
                } else {
                    TextField("Search projects by name or folder", text: $search)
                        .textFieldStyle(.roundedBorder)
                    if projects.isEmpty {
                        ContentUnavailableView.search(text: search)
                    }
                    ScrollView {
                        LazyVStack(spacing: 8) {
                            ForEach(projects) { project in
                                Button {
                                    workspace.openRecent(project)
                                } label: {
                                    HStack(alignment: .top, spacing: 12) {
                                        RecentProjectThumbnail(project: project, loader: workspace.projectThumbnails)
                                        VStack(alignment: .leading, spacing: 5) {
                                            Text(project.name).font(.headline)
                                            Text(project.path).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                                            Text(
                                                "Opened \(project.lastOpened.formatted(.relative(presentation: .named)))"
                                            )
                                            .font(.caption2).foregroundStyle(.secondary)
                                        }
                                        Spacer()
                                        Image(systemName: "chevron.right").foregroundStyle(.tertiary)
                                    }.padding(14).frame(maxWidth: .infinity, alignment: .leading)
                                        .background(.quaternary.opacity(0.45), in: RoundedRectangle(cornerRadius: 10))
                                        .contentShape(Rectangle())
                                }.buttonStyle(.plain)
                                    .help("Reopen \(project.path)")
                                    .contextMenu {
                                        Button("Reveal in Finder") {
                                            NSWorkspace.shared.activateFileViewerSelecting([
                                                URL(fileURLWithPath: ProjectFileLocation.canonical(project.path))
                                            ])
                                        }
                                        Divider()
                                        Button("Rename…") { renamingProject = project }
                                        Button("Clone…") { cloningProject = project }
                                        Divider()
                                        Button("Remove from recents") { workspace.removeRecent(project) }
                                        Button("Delete from Disk…", role: .destructive) {
                                            workspace.deleteRecent(project)
                                        }
                                    }
                                    .disabled(workspace.openingProject || workspace.busy)
                            }
                        }
                    }.frame(maxHeight: .infinity)
                }
            }.frame(minWidth: 390, maxWidth: 720, maxHeight: .infinity, alignment: .topLeading)
        }
        .padding(50).frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(nsColor: .windowBackgroundColor))
        .sheet(item: $renamingProject) { project in
            RenameProjectView(project: project, workspace: workspace)
        }
        .sheet(item: $cloningProject) { project in
            CloneProjectView(project: project, workspace: workspace)
        }
    }
}
