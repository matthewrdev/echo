import EchoMobile
import PhotosUI
import SwiftUI

struct CaptureDetailView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    @Environment(\.verticalSizeClass) private var heightClass
    @Environment(\.dismiss) private var dismiss
    @State private var showingInfo = false
    @State private var managing = false
    @State private var storage = false
    private var currentProject: CaptureProject { model.projects.first(where: { $0.id == project.id }) ?? project }
    @State private var terrain: CaptureTerrain?
    @State private var recordPath = false
    @State private var capturePath = CapturePath()
    @State private var pathAvailable = false
    @State private var clearPath = false
    @State private var plannedTrack: PlannedTrack?
    @State private var located: [LocatedPhoto] = []
    @State private var locationsLoaded = false
    @State private var locationRevision = 0
    @State private var photos: [URL] = []
    @State private var selected: [PhotosPickerItem] = []
    @State private var selectedTab = "workflow"
    @State private var offlineSettings = false
    @State private var fieldCheck = false
    @State private var notes = false
    @State private var sparsePreview = false
    @State private var referenceData: Data?
    @State private var camera = false
    @State private var selectingPhotos = false
    @State private var addingPhotos = false
    @State private var videoPicker = false
    @State private var movie: PhotosPickerItem?
    @State private var libraryPicker = false
    @State private var transfer = false
    @State private var livePairing: DesktopPairing?
    @StateObject private var uploads = LivePhotoTransfer()
    @State private var outputs = CaptureOutputs()
    @State private var addingOutput = false
    @State private var outputName = ""
    @State private var editingOutput = false
    @State private var editingProject = false
    @State private var syncing = false
    @State private var alignment = false
    @State private var drone = false
    @State private var macImport = false
    @State private var refreshID = 0
    @State private var loadedPhotos = false
    @State private var photoIDs: Set<String> = []
    @State private var runs: [SavedDesktopReview] = []
    @State private var activeRunID = ""
    @State private var lastProcessedRunID: String?
    @State private var error: String?

    private var activeRun: SavedDesktopReview? { runs.first { $0.id == activeRunID } ?? runs.first }

    var body: some View {
        TabView(selection: $selectedTab) {
            workflow.tabItem { Label("Workflow", systemImage: "list.number") }.tag("workflow")
            CapturePhotosView(model: model, project: project, photos: photos, selecting: $selectingPhotos)
                .safeAreaInset(edge: .bottom, alignment: .trailing, spacing: 0) {
                    if !selectingPhotos { photoActions }
                }
                .tabItem { Label("Photos", systemImage: "photo.on.rectangle") }.tag("photos")
            CaptureMapView(
                located: located, loading: !locationsLoaded, project: project, library: model.library,
                offlineSettings: $offlineSettings,
                plannedTrack: $plannedTrack, capturePath: capturePath, terrain: terrain, outputs: outputs,
                onDelete: { model.removePhoto($0, from: project) }
            )
            .id(outputs.activeID)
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
        .onChange(of: selectedTab) { _, _ in selectingPhotos = false }
        .task(id: refreshID) { await refreshProject() }
        .task(id: locationRevision) { await refreshLocations() }
        .navigationTitle(currentProject.name).navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItemGroup(placement: .topBarTrailing) {
                if selectedTab == "photos" {
                    if selectingPhotos {
                        Button("Done") { selectingPhotos = false }
                    } else {
                        Button("Send to Mac", systemImage: "laptopcomputer") { transfer = true }
                            .disabled(photos.isEmpty || !model.canManageProjects)
                    }
                }
                Menu {
                    Button("Project info", systemImage: "info.circle") { showingInfo = true }
                    if selectedTab == "photos" && !selectingPhotos {
                        Button("Select photos", systemImage: "checkmark.circle") { selectingPhotos = true }
                            .disabled(photos.isEmpty)
                    }
                    if selectedTab == "map" {
                        Button("Offline download", systemImage: "arrow.down.circle") { offlineSettings = true }
                    }
                    Group {
                        Button("Rename project", systemImage: "pencil") { managing = true }
                        Button("Manage storage", systemImage: "internaldrive") { storage = true }
                        Button("Delete project", systemImage: "trash", role: .destructive) { managing = true }
                    }.disabled(!model.canManageProjects)
                } label: {
                    Label("Project actions", systemImage: "ellipsis.circle")
                }
            }
        }
        .confirmationDialog("Delete this capture’s recorded path?", isPresented: $clearPath, titleVisibility: .visible)
        {
            Button("Delete path", role: .destructive) {
                do {
                    try model.library.saveCapturePath(CapturePath(), in: project)
                    capturePath = CapturePath()
                } catch { self.error = error.localizedDescription }
            }
        }
        .confirmationDialog("Add images", isPresented: $addingPhotos, titleVisibility: .visible) {
            Button("Camera") { camera = true }
            Button("Photo library") { libraryPicker = true }
            Button("Extract photos from video") { videoPicker = true }
            Button("Import from drone") { drone = true }
            Button("Import from Mac") { macImport = true }
        }
        .photosPicker(
            isPresented: $libraryPicker, selection: $selected, selectionBehavior: .ordered,
            matching: .images, preferredItemEncoding: .current
        )
        .photosPicker(isPresented: $videoPicker, selection: $movie, matching: .videos, preferredItemEncoding: .current)
        .onChange(of: movie) { _, selection in
            if let selection {
                model.importVideo(selection, to: project)
                movie = nil
            }
        }
        .onAppear { loadTrack() }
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
        .sheet(isPresented: $notes) {
            FieldNotesView(library: model.library, project: project, photos: photos, located: located)
        }
        .sheet(isPresented: $fieldCheck, onDismiss: fieldCheckDismissed) {
            FieldCheckView(
                photos: photos, saved: activeRun,
                preview: {
                    sparsePreview = true
                    fieldCheck = false
                },
                resume: { data in
                    referenceData = data
                    fieldCheck = false
                })
        }
        .fullScreenCover(isPresented: $camera, onDismiss: cameraDismissed) {
            CaptureCameraScreen(
                logger: model.logger, location: model.location, photoCount: photos.count, located: located,
                plannedTrack: plannedTrack, capturePath: $capturePath, recordPath: recordPath,
                savePath: { try model.library.saveCapturePath($0, in: project) },
                terrain: terrain, referenceData: referenceData,
                onPhoto: model.cameraSaver(for: project) { [livePairing] url in
                    if let livePairing {
                        uploads.add(url, project: project, pairing: livePairing, client: model.transfer)
                    }
                    photoSaved(url)
                }
            )
            .overlay(alignment: .top) {
                if livePairing != nil {
                    Text(uploads.status).font(.caption).padding(6).background(.thinMaterial, in: Capsule())
                        .padding(.top, 60).allowsHitTesting(false)
                }
            }
        }
        .sheet(isPresented: $showingInfo) {
            CaptureProjectInfoView(model: model, project: currentProject, locationsLoaded: locationsLoaded) {
                available, locations in
                photos = available
                photoIDs = Set(available.map(SharedOutput.photoID))
                located = locations
                loadedPhotos = true
                locationsLoaded = true
            }
        }
        .sheet(isPresented: $managing) { CaptureProjectManagerView(model: model, project: currentProject) }
        .sheet(isPresented: $storage) {
            NavigationStack {
                CaptureStorageView(model: model, project: currentProject)
                    .toolbar { Button("Done") { storage = false } }
            }
        }
        .alert("New output", isPresented: $addingOutput) {
            TextField("Name", text: $outputName)
            Button("Cancel", role: .cancel) {}
            Button("Create") { createOutput() }
        } message: {
            Text(
                "Copy the current settings, boundary, photo selection and filters."
            )
        }
        .sheet(isPresented: $editingOutput, onDismiss: reload) {
            CaptureOutputEditor(project: project, library: model.library, catalog: outputs, projectSettings: false)
        }
        .sheet(isPresented: $editingProject, onDismiss: reload) {
            CaptureOutputEditor(project: project, library: model.library, catalog: outputs, projectSettings: true)
        }
        .sheet(isPresented: $syncing, onDismiss: syncingDismissed) {
            NavigationStack {
                MacConnectionView(
                    client: model.transfer, pairings: model.pairings, linkedProjectID: outputs.baseline?.projectId,
                    syncProjectName: currentProject.name
                ) { pairing in
                    SharedProjectSyncView(model: model, project: currentProject, pairing: pairing)
                }.navigationTitle("Shared project")
                    .toolbar { Button("Done") { syncing = false } }
            }
        }
        .sheet(isPresented: $transfer, onDismiss: transferDismissed) {
            NavigationStack {
                MacConnectionView(
                    client: model.transfer, pairings: model.pairings, linkedProjectID: outputs.baseline?.projectId
                ) { pairing in
                    TransferView(
                        client: model.transfer, activity: model.activity, project: currentProject, photos: photos,
                        pairing: pairing
                    ) {
                        livePairing = pairing
                        uploads.begin(pairing)
                        transfer = false
                    }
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
        .fullScreenCover(isPresented: $alignment, onDismiss: alignmentDismissed) {
            LocalAlignmentView(
                engine: model.engine, project: currentProject, photos: photos, client: model.reviews,
                reviewLibrary: model.reviewLibrary, transfer: model.transfer, pairings: model.pairings,
                library: model.library, sampler: model.photoSampler, fieldPreview: sparsePreview)
        }
    }

    private func fieldCheckDismissed() {
        if sparsePreview { alignment = true }
        if referenceData != nil { camera = true }
    }

    private func cameraDismissed() {
        livePairing = nil
        referenceData = nil
        model.revision += 1
    }

    private func syncingDismissed() {
        reload()
        loadTrack()
    }

    private func transferDismissed() {
        if livePairing != nil { camera = true }
    }

    private func alignmentDismissed() {
        sparsePreview = false
        reload()
    }

    private var photoActions: some View {
        let layout = heightClass == .compact ? AnyLayout(HStackLayout(spacing: 8)) : AnyLayout(VStackLayout(spacing: 8))
        return layout {
            Button("Import from Mac", systemImage: "desktopcomputer") { macImport = true }
            Button("Import from drone", systemImage: "antenna.radiowaves.left.and.right") { drone = true }
                .accessibilityIdentifier("import-from-dji")
            Button("Photo library", systemImage: "photo.on.rectangle") { libraryPicker = true }
            Button("Camera", systemImage: "camera.fill") { camera = true }
                .buttonStyle(.borderedProminent)
        }
        .labelStyle(.iconOnly)
        .font(.title3)
        .buttonStyle(.bordered)
        .buttonBorderShape(.circle)
        .controlSize(.large)
        .background(.regularMaterial, in: Capsule())
        .shadow(color: .black.opacity(0.15), radius: 4, y: 2)
        .padding(12)
        .disabled(!model.canManageProjects)
    }

    private var workflow: some View {
        List {
            Section {
                Button("Add images", systemImage: "plus") { addingPhotos = true }
                    .accessibilityIdentifier("add-images").disabled(!model.canManageProjects)
                if let progress = model.videoProgress {
                    ProgressView("Extracting video frames…", value: progress)
                    Text("Up to 180 distinct, sharp frames. Extracted photos have no GPS data.").font(.caption)
                    Button("Stop and keep imported frames", role: .cancel) { model.cancelVideo() }
                } else if model.importing {
                    ProgressView("Importing photographs…")
                }
                if !loadedPhotos && error == nil { ProgressView("Loading photos…") }
                Button("Process", systemImage: "play.fill") { alignment = true }
                    .disabled(model.importing || !loadedPhotos)
            }
            Section("Fieldwork") {
                Button("Before you leave", systemImage: "checklist") { fieldCheck = true }
                    .disabled(photos.isEmpty)
                Button("Field notes", systemImage: "note.text") { notes = true }
                Toggle("Record GPS path in camera", isOn: $recordPath).disabled(!pathAvailable)
                if recordPath {
                    Text("Saves your walking path locally while the camera is open. View it on the Map tab.").font(
                        .caption)
                }
                if !capturePath.segments.isEmpty {
                    Button("Clear recorded path", role: .destructive) { clearPath = true }
                }
            }.disabled(!loadedPhotos || !model.canManageProjects)
            Section("Outputs") {
                Picker("Active output", selection: Binding(get: { outputs.activeID }, set: selectOutput)) {
                    Text("On-device default").tag(String?.none)
                    ForEach(outputs.outputs) { output in Text(output.name).tag(Optional(output.id)) }
                }
                Button("Add output", systemImage: "plus") {
                    outputName = ""
                    addingOutput = true
                }.accessibilityIdentifier("add-output").disabled(!loadedPhotos)
                if let active = outputs.active {
                    Button("Edit output and filters", systemImage: "slider.horizontal.3") { editingOutput = true }
                    if loadedPhotos, let ids = active.imageIds {
                        let missing = Set(ids).subtracting(photoIDs).count
                        if missing > 0 { Text("\(missing) selected photos are not on this device.").font(.footnote) }
                    }
                }
            }.disabled(!model.canManageProjects)
            Section("Shared project") {
                if !uploads.status.isEmpty {
                    Text(uploads.status)
                    Button("Clear transfer and stop pending uploads") { uploads.stop() }
                }
                if let name = outputs.desktopName {
                    Label(name, systemImage: "laptopcomputer")
                    if let date = outputs.lastSync { LabeledContent("Last sync", value: date.formatted()) }
                    Button("Project settings", systemImage: "gearshape") { editingProject = true }
                }
                Button(
                    outputs.baseline == nil ? "Link to Mac project" : "Sync with Mac",
                    systemImage: "arrow.triangle.2.circlepath"
                ) {
                    syncing = true
                }
            }.disabled(!model.canManageProjects)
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

    private func selectOutput(_ id: String?) {
        do {
            var current = try model.library.outputs(in: project)
            current.activeID = id
            try model.library.saveOutputs(current, in: project)
            outputs = current
        } catch { self.error = error.localizedDescription }
    }

    private func createOutput() {
        do {
            let name = outputName.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !name.isEmpty else { throw MobileError("Enter an output name.") }
            var current = try model.library.outputs(in: project)
            let configuration = try model.library.processingConfiguration(in: project)
            let copyingDefault = current.active == nil
            try current.add(name: name, configuration: configuration)
            if copyingDefault {
                let selection = try model.library.previewSelection(in: project)
                if selection.count < photos.count {
                    current.outputs[current.outputs.count - 1].imageIds = selection.map(SharedOutput.photoID).sorted()
                }
            }
            try model.library.saveOutputs(current, in: project)
            outputs = current
        } catch { self.error = error.localizedDescription }
    }

    private func loadTrack() {
        do {
            capturePath = try model.library.capturePath(in: project)
            pathAvailable = true
        } catch {
            pathAvailable = false
            recordPath = false
            self.error = error.localizedDescription
        }
        do {
            let directory = model.library.imagesDirectory(for: project).deletingLastPathComponent()
            plannedTrack = try PlannedTrackStore(directory: directory).load()
            terrain = try CaptureTerrainStore(directory: directory).load()
        } catch { self.error = error.localizedDescription }
    }

    private func reload() {
        refreshID += 1
    }

    private func refreshLocations() async {
        guard loadedPhotos else { return }
        let snapshot = photos
        let result = await model.locationIndex.refresh(project: project.id, photos: snapshot)
        guard !Task.isCancelled else { return }

        // A camera save can finish while the original collection is being indexed.
        let added = Set(photos.dropFirst(snapshot.count))
        located = result + located.filter { added.contains($0.url) }
        locationsLoaded = true
    }

    private func photoSaved(_ url: URL) {
        guard camera else {
            model.revision += 1
            return
        }
        guard !photos.contains(url) else { return }
        photos.append(url)
        Task {
            guard let photo = await model.locationIndex.insert(project: project.id, photo: url) else { return }
            if photos.contains(url), !located.contains(where: { $0.url == url }) {
                located.append(photo)
            }
        }
    }

    private func refreshProject() async {
        do {
            outputs = try model.library.outputs(in: project)
            let available = try await model.photos(project)
            try Task.checkCancellation()
            if !camera {
                let remaining = Set(available)
                located.removeAll { !remaining.contains($0.url) }
                photos = available
                locationRevision += 1
                loadedPhotos = true
                photoIDs = Set(available.map(SharedOutput.photoID))
            }
            runs = try await model.savedReviews().filter { $0.review.projectId == "mobile-" + project.id.uuidString }
            if let completed = model.engine.saved, completed.review.projectId == "mobile-" + project.id.uuidString,
                completed.id != lastProcessedRunID
            {
                activeRunID = completed.id
                lastProcessedRunID = completed.id
            }
            if !runs.contains(where: { $0.id == activeRunID }) { activeRunID = runs.first?.id ?? "" }
        } catch {
            if !Task.isCancelled { self.error = error.localizedDescription }
        }
    }
}
