import EchoMobile
import SwiftUI

struct CaptureLibraryView: View {
    @ObservedObject var model: CaptureViewModel
    @State private var creating = false
    @State private var about = false
    @State private var managing: CaptureProject?
    @State private var storageProject: CaptureProject?
    @State private var deleting: CaptureProject?
    @State private var name = ""
    @State private var latest: [String: SavedDesktopReview] = [:]

    var body: some View {
        NavigationStack {
            List {
                Section("Captures on this device") {
                    if model.projects.isEmpty {
                        ContentUnavailableView {
                            Label("Your first capture", systemImage: "camera")
                        } description: {
                            Text("Photograph your subject from overlapping angles.")
                        } actions: {
                            Button("Add a capture", systemImage: "plus") {
                                name = ""
                                creating = true
                            }.buttonStyle(.borderedProminent).accessibilityIdentifier("add-first-capture")
                        }
                    }
                    ForEach(model.projects) { project in
                        NavigationLink {
                            CaptureDetailView(model: model, project: project)
                        } label: {
                            CaptureProjectRow(project: project, latest: latest["mobile-" + project.id.uuidString])
                        }
                        .contextMenu {
                            Button("Rename", systemImage: "pencil") { managing = project }
                            Button("Manage storage", systemImage: "internaldrive") { storageProject = project }
                            Button("Delete project", systemImage: "trash", role: .destructive) { deleting = project }
                        }
                        .swipeActions(edge: .trailing, allowsFullSwipe: false) {
                            Button("Delete", role: .destructive) { deleting = project }
                            Button("Rename", systemImage: "pencil") { managing = project }.tint(.blue)
                        }
                        .disabled(!model.canManageProjects)
                    }
                }
            }
            .navigationTitle("").navigationBarTitleDisplayMode(.inline)
            .onAppear { loadPreviews() }
            .onChange(of: model.revision) { _, _ in loadPreviews() }
            .onChange(of: model.engine.saved?.id) { _, _ in loadPreviews() }
            .toolbar {
                ToolbarItem(placement: .topBarLeading) {
                    Button {
                        about = true
                    } label: {
                        Image("EchoMark").renderingMode(.original).resizable().scaledToFit()
                            .frame(width: 28, height: 28).padding(8)
                    }
                    .accessibilityLabel("About Echo").accessibilityIdentifier("about-echo")
                }
                ToolbarItem(placement: .topBarTrailing) {
                    NavigationLink {
                        DesktopReviewsView(model: model)
                    } label: {
                        Image(systemName: "clock.arrow.circlepath")
                    }
                    .accessibilityLabel("Saved results")
                }
                ToolbarItemGroup(placement: .topBarTrailing) {
                    Button("New capture", systemImage: "plus") {
                        name = ""
                        creating = true
                    }
                }
            }
            .sheet(item: $managing) { CaptureProjectManagerView(model: model, project: $0) }
            .sheet(item: $storageProject) { project in
                NavigationStack {
                    CaptureStorageView(model: model, project: project)
                        .toolbar { Button("Done") { storageProject = nil } }
                }
            }
            .confirmationDialog(
                "Delete project?", isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }),
                titleVisibility: .visible
            ) {
                if let project = deleting {
                    Button("Delete project and all local files", role: .destructive) {
                        _ = model.remove(project)
                        deleting = nil
                    }
                }
            } message: {
                Text(
                    "Permanently delete \(deleting?.name ?? "this project"), its original photographs, settings and saved runs from this iPhone. Copies on the Mac are unaffected."
                )
            }
            .sheet(isPresented: $about) { EchoAboutView(model: model) }
            .alert("New capture", isPresented: $creating) {
                TextField("Capture name", text: $name)
                Button("Create") { model.create(name: name) }
                Button("Cancel", role: .cancel) {}
            }
            .alert("Echo", isPresented: Binding(get: { model.error != nil }, set: { if !$0 { model.error = nil } })) {
                Button("OK") { model.error = nil }
            } message: {
                Text(model.error ?? "")
            }
        }
    }

    private func loadPreviews() {
        do {
            let runs = try model.reviewLibrary.reviews()
            latest = Dictionary(runs.map { ($0.review.projectId, $0) }, uniquingKeysWith: { first, _ in first })
            for run in runs where run.isProjectBanner { latest[run.review.projectId] = run }
        } catch { model.error = error.localizedDescription }
    }
}
