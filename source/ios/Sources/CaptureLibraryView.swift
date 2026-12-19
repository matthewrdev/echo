import EchoMobile
import SwiftUI

struct CaptureLibraryView: View {
    @ObservedObject var model: CaptureViewModel
    @State private var scans = false
    @State private var showingFlights = false
    @State private var creating = false
    @State private var showingSavedResults = false
    @State private var selectedProjectID: UUID?
    @State private var about = false
    @State private var managing: CaptureProject?
    @State private var storageProject: CaptureProject?
    @State private var deleting: CaptureProject?
    @State private var name = ""
    @State private var latest: [String: SavedDesktopReview] = [:]

    var body: some View {
        NavigationSplitView {
            List(selection: $selectedProjectID) {
                Section {
                    Button("LiDAR scans", systemImage: "cube.transparent") { scans = true }
                        .disabled(!model.canManageProjects)
                }
                Section("Captures on this device") {
                    if model.projects.isEmpty {
                        CaptureEmptyStateView {
                            name = ""
                            creating = true
                        }
                        .disabled(!model.canManageProjects)
                    }
                    ForEach(model.projects) { project in
                        NavigationLink(value: project.id) {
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
            .task(id: "\(model.revision)-\(model.engine.saved?.id ?? "")") { await loadPreviews() }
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
                    Button {
                        showingSavedResults = true
                    } label: {
                        Image(systemName: "clock.arrow.circlepath")
                    }
                    .accessibilityLabel("Saved results")
                }
                ToolbarItemGroup(placement: .topBarTrailing) {
                    Button("Flight plan vs actual", systemImage: "point.topleft.down.to.point.bottomright.curvepath") {
                        showingFlights = true
                    }
                    Button("New capture", systemImage: "plus") {
                        name = ""
                        creating = true
                    }.keyboardShortcut("n")
                }
            }
            .sheet(isPresented: $scans) { ScanLibraryView(library: model.scans) }
            .sheet(isPresented: $showingFlights) {
                NavigationStack {
                    FlightComparisonView().toolbar {
                        ToolbarItem(placement: .cancellationAction) { Button("Done") { showingFlights = false } }
                    }
                }
            }
            .sheet(isPresented: $showingSavedResults) {
                NavigationStack {
                    DesktopReviewsView(model: model)
                        .toolbar {
                            ToolbarItem(placement: .cancellationAction) {
                                Button("Done") { showingSavedResults = false }
                            }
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
                    "Permanently delete \(deleting?.name ?? "this project"), its original photographs, settings and saved runs from this device. Copies on the Mac are unaffected."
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
        } detail: {
            if let project = model.projects.first(where: { $0.id == selectedProjectID }) {
                NavigationStack {
                    CaptureDetailView(model: model, project: project)
                }.id(project.id)
            } else {
                ContentUnavailableView(
                    "Select a capture", systemImage: "camera",
                    description: Text("Choose a capture to review photos, process, and inspect results."))
            }
        }
    }

    private func loadPreviews() async {
        do {
            let runs = try await model.savedReviews()
            latest = Dictionary(runs.map { ($0.review.projectId, $0) }, uniquingKeysWith: { first, _ in first })
            for run in runs where run.isProjectBanner { latest[run.review.projectId] = run }
        } catch {
            if !Task.isCancelled { model.error = error.localizedDescription }
        }
    }
}
