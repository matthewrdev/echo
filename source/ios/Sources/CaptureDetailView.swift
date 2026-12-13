import EchoMobile
import PhotosUI
import SwiftUI

struct CaptureDetailView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    @Environment(\.dismiss) private var dismiss
    @State private var managing = false
    @State private var storage = false
    private var currentProject: CaptureProject { model.projects.first(where: { $0.id == project.id }) ?? project }
    @State private var photos: [URL] = []
    @State private var selected: [PhotosPickerItem] = []
    @State private var selectedTab = "workflow"
    @State private var camera = false
    @State private var addingPhotos = false
    @State private var libraryPicker = false
    @State private var transfer = false
    @State private var alignment = false
    @State private var drone = false
    @State private var macImport = false
    @State private var runs: [SavedDesktopReview] = []
    @State private var activeRunID = ""
    @State private var lastProcessedRunID: String?
    @State private var error: String?

    private var activeRun: SavedDesktopReview? { runs.first { $0.id == activeRunID } ?? runs.first }

    var body: some View {
        TabView(selection: $selectedTab) {
            workflow.tabItem { Label("Workflow", systemImage: "list.number") }.tag("workflow")
            CapturePhotosView(model: model, project: project)
                .safeAreaInset(edge: .top) { photoActions }
                .tabItem { Label("Photos", systemImage: "photo.on.rectangle") }.tag("photos")
            CaptureMapView(photos: photos, project: project, library: model.library)
                .tabItem { Label("Map", systemImage: "map") }.tag("map")
            SavedResultGrid(
                runs: runs, client: model.reviews, reviewLibrary: model.reviewLibrary,
                canManage: model.canManageProjects,
                rename: { try model.renameResult($0, to: $1) },
                remove: { try model.clean(project, runID: $0.id, intermediatesOnly: $1) },
                chooseBanner: { try model.setProjectBanner($0) }
            )
            .tabItem { Label("Results", systemImage: "clock.arrow.circlepath") }.tag("results")
        }
        .navigationTitle(currentProject.name).navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItemGroup(placement: .topBarTrailing) {
                Menu {
                    Button("Rename project", systemImage: "pencil") { managing = true }
                    Button("Manage storage", systemImage: "internaldrive") { storage = true }
                    Button("Delete project", systemImage: "trash", role: .destructive) { managing = true }
                } label: {
                    Label("Project actions", systemImage: "ellipsis.circle")
                }
                .disabled(!model.canManageProjects)

            }
        }
        .confirmationDialog("Add images", isPresented: $addingPhotos, titleVisibility: .visible) {
            Button("Camera") { camera = true }
            Button("Photo library") { libraryPicker = true }
            Button("Import from drone") { drone = true }
            Button("Import from Mac") { macImport = true }
        }
        .photosPicker(
            isPresented: $libraryPicker, selection: $selected, selectionBehavior: .ordered,
            matching: .images, preferredItemEncoding: .current
        )
        .onAppear(perform: reload)
        .onChange(of: model.revision) { _, _ in
            if model.projects.contains(where: { $0.id == project.id }) { reload() } else { dismiss() }
        }
        .onChange(of: selected) { _, items in
            guard !items.isEmpty else { return }
            Task {
                await model.importPhotos(items, to: project)
                selected = []
            }
        }
        .fullScreenCover(isPresented: $camera) {
            CaptureCameraScreen(
                logger: model.logger, location: model.location, photos: photos,
                onPhoto: { model.save($0, to: project) })
        }
        .sheet(isPresented: $managing) { CaptureProjectManagerView(model: model, project: currentProject) }
        .sheet(isPresented: $storage) {
            NavigationStack {
                CaptureStorageView(model: model, project: currentProject)
                    .toolbar { Button("Done") { storage = false } }
            }
        }
        .sheet(isPresented: $transfer) {
            NavigationStack {
                MacConnectionView(client: model.transfer, pairings: model.pairings) { pairing in
                    TransferView(client: model.transfer, project: currentProject, photos: photos, pairing: pairing)
                }
                .navigationTitle("Send to Mac")
                .toolbar { Button("Done") { transfer = false } }
            }
        }
        .sheet(isPresented: $macImport, onDismiss: reload) {
            DesktopPhotoImportView(model: model, project: project)
        }
        .sheet(isPresented: $drone, onDismiss: reload) {
            DroneImportView(model: model.droneImport, project: project)
        }
        .fullScreenCover(isPresented: $alignment, onDismiss: reload) {
            LocalAlignmentView(
                engine: model.engine, project: currentProject, photos: photos, client: model.reviews,
                reviewLibrary: model.reviewLibrary, transfer: model.transfer, pairings: model.pairings,
                library: model.library, sampler: model.photoSampler)
        }
    }

    private var photoActions: some View {
        VStack(spacing: 4) {
            HStack(spacing: 12) {
                Text("\(photos.count) photographs").font(.subheadline).foregroundStyle(.secondary)
                Spacer()
                Button("Send to Mac") { transfer = true }
                    .disabled(photos.isEmpty)
                    .fixedSize(horizontal: true, vertical: false)
                Button("Add images", systemImage: "plus") { addingPhotos = true }
                    .accessibilityIdentifier("add-images")
            }
            .labelStyle(.iconOnly).buttonStyle(.bordered).disabled(!model.canManageProjects)
            if model.importing { ProgressView("Importing photographs…").font(.caption) }
        }.padding(.horizontal).padding(.vertical, 8).background(.bar)
    }

    private var workflow: some View {
        List {
            Section {
                Button("Add images", systemImage: "plus") { addingPhotos = true }
                    .accessibilityIdentifier("add-images").disabled(!model.canManageProjects)
                if model.importing { ProgressView("Importing photographs…") }
                Button("Process", systemImage: "play.fill") { alignment = true }
                    .disabled(model.importing)
            }
            Section("Reconstruction stages") {
                if !runs.isEmpty {
                    Picker("Run", selection: $activeRunID) {
                        ForEach(runs) { run in
                            Text(
                                "\(run.customName ?? run.savedDate.formatted(date: .abbreviated, time: .shortened)) · \(run.review.runId.prefix(6))"
                            ).tag(run.id)
                        }
                    }
                }
                ForEach(Array(MobilePipelineStage.allCases.enumerated()), id: \.element) { index, stage in
                    if let run = activeRun, StageArtifactView.available(stage, in: run) {
                        NavigationLink {
                            StageArtifactView(
                                stage: stage, saved: run, client: model.reviews, reviewLibrary: model.reviewLibrary)
                        } label: {
                            stageLabel(stage, index: index, complete: true)
                        }
                    } else {
                        stageLabel(stage, index: index, complete: false).foregroundStyle(.secondary)
                    }
                }
                if activeRun == nil { Text("Run reconstruction to inspect each stage.").font(.caption) }
                if let error { Text(error).foregroundStyle(.red) }
            }
        }
    }

    private func stageLabel(_ stage: MobilePipelineStage, index: Int, complete: Bool) -> some View {
        HStack {
            Text("\(index + 1)").monospacedDigit().foregroundStyle(.secondary).frame(width: 20)
            Label(stage.title, systemImage: stage.symbol)
            Spacer()
            Image(systemName: complete ? "checkmark.circle.fill" : "circle").foregroundStyle(
                complete ? Color.green : .secondary)
        }
    }

    private func reload() {
        photos = model.photos(project)
        do {
            runs = try model.reviewLibrary.reviews().filter { $0.review.projectId == "mobile-" + project.id.uuidString }
            if let completed = model.engine.saved, completed.review.projectId == "mobile-" + project.id.uuidString,
                completed.id != lastProcessedRunID
            {
                activeRunID = completed.id
                lastProcessedRunID = completed.id
            }
            if !runs.contains(where: { $0.id == activeRunID }) { activeRunID = runs.first?.id ?? "" }
        } catch { self.error = error.localizedDescription }
    }
}
