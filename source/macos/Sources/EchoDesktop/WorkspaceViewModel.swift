import AppKit
import Combine
import EchoJobs
import EchoMobile
import SwiftUI

@MainActor
final class WorkspaceViewModel: ObservableObject, ApplicationWork {
    var depthRangeAlignmentRunID: String? {
        let run = savedArtifactSources[.alignment] ?? displayedRun
        return run?.artifacts["alignment"] == nil ? nil : run?.id
    }

    func estimateDepthRange(settings: ProcessingSettings) async throws -> DepthRangePreview {
        guard let run = depthRangeAlignmentRunID else { throw CocoaError(.fileNoSuchFile) }
        return try await client.depthRange(root: root, run: run, settings: settings)
    }

    func measureVolume(surface: MeshMeasurementSurface = .model) async throws -> MeshMeasurementResult {
        guard let run = savedArtifactSources[.mesh] ?? displayedRun else { throw CocoaError(.fileNoSuchFile) }
        return try await client.measureVolume(root: root, run: run.id, surface: surface)
    }

    private let previewControl: LivePreviewControl
    @Published var qualityReportRun: String?

    func savedRun(id: String) -> RunData? { savedRuns.first { $0.id == id } }

    func qualityReport(runID: String) async throws -> DesktopReview {
        try await client.qualityReport(root: root, run: runID)
    }

    func loadQualityReport() async throws -> DesktopReview {
        let run = qualityReportRun ?? displayedRun?.id ?? selectedRun
        return try await client.qualityReport(root: root, run: run)
    }

    let processingQueue: ProcessingQueue?
    private var queueObservation: AnyCancellable?
    private let client: ProjectClient
    private let clipboard: TextClipboard
    private let recentProjectStore: RecentProjectStore
    let fileDialogLocations: FileDialogLocations
    private var recordedRoot = ""
    private let logReader: RunLogReader
    private let eventFormatter: RunEventFormatter
    private let commandLog: CLICommandLog?
    private var applyingProgress = false
    private var refreshing = false
    private var pendingArtifactReload = false
    private var lastPollFiles: WorkspacePollFiles?
    private var lastPollRoot = ""
    private var lastPollSelection = ""
    private var lastRecoveryCheck: Date?
    private var logIDs: Set<Int> = []
    private var savedRunKey = ""
    private var savedRuns: [RunData] = []
    private var savedArtifactSources: [PipelineStage: RunData] = [:]
    @Published private(set) var displayedRun: RunData?
    @Published private(set) var retainedStages: Set<PipelineStage> = []
    let projectThumbnails: ProjectThumbnailLoader?
    let telemetry = TelemetryHistory()
    let texturePriorityEditor = TexturePriorityEditorModel()
    let textureRestorationEditor = TextureRestorationEditorModel()
    let colourGrading = ColourGradingModel()
    let performance: PerformanceTraceViewModel

    @Published var newProjectRequest: NewProjectRequest?
    @Published var showsMobileReceiver = false
    @Published private(set) var quickStartDirectory: URL?
    @Published var recentProjects: [RecentProject]
    @Published var openingProject = false
    @Published private(set) var renamingProject = false
    @Published var showsTelemetry = false
    @Published var openingError: String?
    @Published private(set) var outputMode: ProcessingOutputMode = .full
    @Published private(set) var defaultOutputMode: ProcessingOutputMode
    @Published private(set) var outputModeOverride: ProcessingOutputMode?
    var livePreviewsEnabled: Bool { outputMode == .full }
    @Published var root: String {
        didSet {
            if oldValue != root { hostJob = nil }
            outputMode = previewControl.mode(root: root)
            outputModeOverride = previewControl.overrideMode(root: root)
        }
    }
    @Published var inspection: Inspection? {
        didSet {
            if let project = inspection?.project, project.id != oldValue?.project.id {
                selectedArtifactID = "default"
                regionDEM = ""
                preview = nil
                loadArtifactEditors()
            }
            guard !applyingProgress else { return }
            if let project = inspection?.project, let saved = inspection?.run?.snapshot {
                firstOutdatedStage = ProcessingImpact().firstChangedStage(
                    from: saved, to: project.selectingArtifact(selectedArtifactID))
            } else {
                firstOutdatedStage = nil
            }
        }
    }
    @Published private(set) var firstOutdatedStage: PipelineStage?
    @Published var storageInventory: ArtifactStorageInventory?
    @Published var runs: [RunSummary] = []
    @Published private(set) var artifactRuns: [RunSummary] = []
    @Published var selectedRun = "latest"
    @Published var selectedArtifactID = "default" {
        didSet {
            guard selectedArtifactID != oldValue else { return }
            regionDEM = ""
            selectedRun = "latest"
            displayedRun = nil
            retainedStages = []
            savedArtifactSources = [:]
            artifactRuns = []
            if let current = inspection {
                inspection = Inspection(
                    projectRoot: current.projectRoot, project: current.project, run: nil,
                    reconstruction: nil, cloud: nil)
            }
            loadArtifactEditors()
            lastPollFiles = nil
            if refreshing {
                pendingArtifactReload = true
            } else if inspection != nil {
                Task { await reload() }
            }
        }
    }
    @Published var selectedPhotoID: String?
    @Published var query = ""
    @Published var selectedSet = "All sets"
    @Published var locationFilter = "All images"
    @Published private var preview: RegionPreview?
    private var previewIdentity = ""
    @Published var regionDEM = ""

    var regionIdentity: String {
        "\(root)/\(inspection?.project.id ?? "")/\(inspection?.project.revision ?? -1)/\(selectedArtifactID)"
    }

    var regionPreview: RegionPreview? { previewIdentity == regionIdentity ? preview : nil }
    var regionCount: Int? { regionPreview?.included.count }

    func loadRegionPreview() async throws {
        let identity = regionIdentity
        let result = try await client.regionPreview(root: root, artifact: selectedArtifactID)
        try Task.checkCancellation()
        guard identity == regionIdentity, result.revision == inspection?.project.revision else {
            throw CLIError(message: "Project changed. Refresh the preview.")
        }
        previewIdentity = identity
        preview = result
    }

    func regionTerrain(source: String) async throws -> CaptureTerrain {
        try await client.regionTerrain(root: root, artifact: selectedArtifactID, source: source)
    }

    @Published var destination = WorkspaceDestination.images
    @Published var imagesViewMode = ImagesViewMode.tiles
    private var lastArtifactStage = PipelineStage.alignment
    @Published var sheet: WorkspaceSheet?
    @Published var settingsSection = ProjectSettingsSection.quality
    @Published var photoTrimmingOptions = PhotoTrimmingOptions() {
        didSet { photoTrimmingPreview = nil }
    }
    @Published private(set) var photoTrimmingPreview: PhotoTrimmingPlan?
    @Published private(set) var logs: [RunLogEntry] = []
    @Published var commands: [CLICommandInvocation] = []
    @Published var commandLogError: String?
    @Published var workingRun: RunData?
    @Published var cancelRequested = false
    @Published var cancellationRequestedAt: Date?
    @Published var busy = false
    @Published private(set) var importingPhotos = false
    @Published private(set) var photoImportProgress: PhotoImportProgress?
    @Published private(set) var quitting = false
    @Published var status = "Open or create a project to begin."
    @Published var errorMessage: String?
    @Published var pendingChange: ProjectEditRequest?

    init(
        client: ProjectClient, project: String, logReader: RunLogReader, eventFormatter: RunEventFormatter,
        recentProjectStore: RecentProjectStore, clipboard: TextClipboard, commandLog: CLICommandLog? = nil,
        projectThumbnails: ProjectThumbnailLoader? = nil,
        fileDialogLocations: FileDialogLocations = FileDialogLocations(defaults: .standard),
        previewControl: LivePreviewControl = LivePreviewControl(files: .default),
        processingQueue: ProcessingQueue? = nil
    ) {
        self.processingQueue = processingQueue
        self.previewControl = previewControl
        defaultOutputMode = previewControl.defaultMode
        self.clipboard = clipboard
        self.recentProjectStore = recentProjectStore
        self.fileDialogLocations = fileDialogLocations
        quickStartDirectory = fileDialogLocations.quickStartDirectory
        recentProjects = recentProjectStore.load()
        self.logReader = logReader
        self.eventFormatter = eventFormatter
        self.client = client
        performance = PerformanceTraceViewModel(client: client, fileDialogLocations: fileDialogLocations)
        self.commandLog = commandLog
        self.projectThumbnails = projectThumbnails
        root = project.isEmpty ? "" : ProjectFileLocation.root(URL(fileURLWithPath: project)).path
        outputMode = previewControl.mode(root: root)
        outputModeOverride = previewControl.overrideMode(root: root)
        queueObservation = processingQueue?.objectWillChange.sink { [weak self] in self?.objectWillChange.send() }
    }

    func regionRefinementArtifact() -> ProjectArtifact {
        var artifact = selectedProjectArtifact
        artifact.id = UUID().uuidString
        artifact.filterInputImageIds = nil
        artifact.name += " · region refinement"
        artifact.settings = displayedRun?.snapshot.settings ?? processingSettings
        artifact.metadata["sourceRunId"] = displayedRun?.id
        return artifact
    }

    func enqueue(target: PipelineStage, memoryMiB: Int) {
        guard canRunGroups, let project = inspection?.project, var settings = processingSettings else { return }
        settings.processingMemoryBudgetMb = memoryMiB
        processingQueue?.enqueue(
            QueuedProcessingJob(
                root: root, projectID: project.id, projectName: project.name, revision: project.revision,
                artifactID: selectedArtifactID, target: target.rawValue, settings: settings))
    }

    func setLivePreviewsEnabled(_ enabled: Bool) {
        setOutputMode(enabled ? .full : .stages)
    }

    func setOutputMode(_ mode: ProcessingOutputMode) {
        setOutputModeOverride(mode)
    }

    func setDefaultOutputMode(_ mode: ProcessingOutputMode) {
        previewControl.defaultMode = mode
        defaultOutputMode = mode
        synchronizeOutputMode()
    }

    func setOutputModeOverride(_ mode: ProcessingOutputMode?) {
        do {
            try previewControl.setOverride(mode, root: root)
            outputModeOverride = previewControl.overrideMode(root: root)
            outputMode = previewControl.mode(root: root)
        } catch {
            errorMessage = "Could not change results during processing: \(error.localizedDescription)"
        }
    }

    @discardableResult
    private func synchronizeOutputMode() -> Bool {
        do {
            try previewControl.synchronize(root: root)
            outputModeOverride = previewControl.overrideMode(root: root)
            outputMode = previewControl.mode(root: root)
            return true
        } catch {
            errorMessage = "Could not apply results during processing: \(error.localizedDescription)"
            return false
        }
    }

    var projectCatalog: ProjectCatalog {
        inspection?.project.catalog ?? ProjectCatalog()
    }

    var selectedProjectArtifact: ProjectArtifact {
        projectCatalog.artifacts.first { $0.id == selectedArtifactID }
            ?? ProjectArtifact(id: "default", name: "Default")
    }

    var processingSettings: ProcessingSettings? {
        selectedProjectArtifact.settings ?? inspection?.project.settings
    }

    private func loadArtifactEditors() {
        let settings = processingSettings
        colourGrading.cancel()
        colourGrading.load(settings?.colourGrade)
        let alignment = displayedRun?.artifacts["alignment"] ?? ""
        textureRestorationEditor.load(settings?.textureRestoration, alignment: alignment)
        texturePriorityEditor.load(settings?.texturePriority, alignment: alignment)
    }

    var selectedPhoto: Photo? {
        inspection?.project.images.first { $0.id == selectedPhotoID }
    }

    var depthQualityRequest: DepthStageQualityRequest? {
        DepthStageQualityRequest(root: root, run: savedArtifactSources[.depth] ?? displayedRun)
    }

    var selectedStage: PipelineStage {
        get {
            if case .artifact(let stage) = destination { return stage }
            return lastArtifactStage
        }
        set {
            lastArtifactStage = newValue
            destination = .artifact(newValue)
        }
    }

    @Published private(set) var hostJob: EchoHostJob?
    var needsTerminationReview: Bool {
        processingQueue?.host == nil ? isWorking : busy || processingQueue?.running == true
    }

    private func updateHostJob() {
        let previous = hostJob
        let current = processingQueue?.host?.active(root: root, run: activeRun?.id)
        if previous?.id != current?.id || previous?.state != current?.state || previous?.message != current?.message
            || previous?.progress != current?.progress
        {
            hostJob = current
            if current == nil && activeRun == nil {
                cancelRequested = false
                cancellationRequestedAt = nil
            }
        }
    }

    var activeRun: RunSummary? { runs.first { $0.status == "running" } }
    var canEdit: Bool { !quitting && !busy && activeRun == nil && hostJob == nil && processingQueue?.running != true }
    var canResume: Bool {
        guard canEdit, let run = inspection?.run else { return false }
        return ["cancelled", "failed", "needs-input"].contains(run.status)
    }
    var sets: [String] { ["All sets"] + Set(inspection?.project.images.flatMap(\.sets) ?? []).sorted() }

    var photoGroups: [PhotoGroup] {
        var groups: [String: [Photo]] = [:]
        for photo in filteredPhotos {
            for name in photo.sets.isEmpty ? ["Ungrouped"] : photo.sets {
                groups[name, default: []].append(photo)
            }
        }
        return groups.keys.sorted().map { PhotoGroup(name: $0, photos: groups[$0]!) }
    }

    var isWorking: Bool { busy || hostJob != nil || activeRun != nil || processingQueue?.running == true }
    var showsProgress: Bool {
        let needsAttention = ["failed", "needs-input"].contains(inspection?.run?.status ?? "")
        return isWorking || needsAttention || showsTelemetry
    }
    var viewingDescription: String {
        selectedRun == "latest"
            ? "Latest results · \(selectedProjectArtifact.name)"
            : "Viewing saved run \(selectedRun.prefix(8))"
    }
    var savedResultsNotice: String {
        inspection?.run?.status == "running"
            ? "Showing saved results while this run validates reusable work."
            : "Showing completed results from an earlier run. Stopping processing keeps saved work available."
    }
    var geographicRun: RunData? {
        guard let run = displayedRun else { return nil }
        for stage in [PipelineStage.export, .texture, .mesh, .alignment] {
            if run.artifacts[stage.rawValue] != nil { return savedArtifactSources[stage] ?? run }
        }
        return run
    }
    var savedStageCount: Int {
        PipelineStage.allCases.filter { workingRun?.artifacts[$0.rawValue] != nil }.count
    }
    var progressTitle: String {
        if importingPhotos { return "Importing photos" }
        if isWorking, let stage = workingRun?.progress.flatMap({ PipelineStage(rawValue: $0.stage) }) {
            if workingRun?.progress?.phase == "checking" {
                let target = workingRun.flatMap { PipelineStage(rawValue: $0.target) }?.title ?? "next stage"
                return "Preparing \(target) · checking saved \(stage.title)"
            }
            return "\(stage.title) · stage \((PipelineStage.allCases.firstIndex(of: stage) ?? 0) + 1) of 9"
        }
        if let hostJob { return "Echo Host · " + hostJob.state.capitalized }
        if isWorking { return "Working…" }
        switch inspection?.run?.status {
        case "completed": return "Processing complete"
        case "failed", "needs-input": return "Processing needs attention"
        case "cancelled": return "Processing stopped · saved work retained"
        default: return "Ready to process"
        }
    }
    var progressMessage: String {
        if importingPhotos { return photoImportProgress?.detail ?? "Counting photos…" }
        if cancelRequested {
            return "Stopping… Your saved results will be kept."
        }
        if isWorking { return workingRun?.progress?.message ?? hostJob?.message ?? status }
        if inspection?.run?.status == "cancelled" {
            return
                "Saved results are still available. Right-click a stage and choose Resume saved run to reuse saved work and repeat unfinished steps."
        }
        if let error = inspection?.run?.error { return error }
        return inspection?.run == nil
            ? "Choose a stage, then Process to that stage. Earlier stages run automatically."
            : "Choose an artifact in the workspace tree to inspect its saved output."
    }

    var progressActivity: String {
        if importingPhotos { return progressTitle }
        if hostJob?.state == "paused" { return "Echo Host · Paused" }
        if isWorking, !cancelRequested, let title = workingRun?.progress?.stepActivityTitle {
            return title
        }
        guard isWorking, !cancelRequested, let progress = workingRun?.progress,
            let operation = progress.operation, !operation.isEmpty, progress.phase != "checking"
        else { return progressTitle }
        return operation
    }

    var progressDetail: String {
        if importingPhotos { return photoImportProgress?.summary ?? "Counting photos…" }
        if hostJob?.state == "queued" { return "Queued on Echo Host. You can close Echo." }
        if cancelRequested { return "Stopping… Your saved results will be kept." }
        if isWorking, workingRun?.progress?.phase == "checking" {
            return
                "Validating saved checkpoints. Existing results remain available; reconstruction is reused when compatible."
        }
        if isWorking, let progress = workingRun?.progress, let counts = progress.countSummary {
            return progress.message.isEmpty ? counts : "\(progress.message)\n\(counts)"
        }
        return progressMessage
    }

    func stageStatus(_ stage: PipelineStage) -> String {
        if let firstOutdatedStage, ProcessingImpact().stages(from: firstOutdatedStage).contains(stage),
            displayedRun?.artifacts[stage.rawValue] != nil
        {
            return "Out of date"
        }
        if retainedStages.contains(stage) {
            return inspection?.run?.status == "running" ? "Saved · awaiting validation" : "Saved from earlier run"
        }
        if displayedRun?.artifacts[stage.rawValue] != nil { return "Saved" }
        if inspection?.run?.artifacts[stage.rawValue + "Preview"] != nil {
            return inspection?.run?.status == "running" ? "Live preview" : "Partial preview"
        }
        if inspection?.run?.status == "running", inspection?.run?.progress?.stage == stage.rawValue {
            return "Processing"
        }
        return "Not processed"
    }

    func stageSymbol(_ stage: PipelineStage) -> String {
        switch stageStatus(stage) {
        case "Out of date": return "exclamationmark.triangle.fill"
        case "Saved", "Saved · awaiting validation", "Saved from earlier run": return "checkmark.circle.fill"
        case "Live preview", "Processing": return "arrow.trianglehead.2.clockwise.rotate.90"
        case "Partial preview": return "circle.lefthalf.filled"
        default: return "circle"
        }
    }

    func stageColor(_ stage: PipelineStage) -> Color {
        switch stageStatus(stage) {
        case "Out of date": return .orange
        case "Saved", "Saved · awaiting validation", "Saved from earlier run": return .green
        case "Live preview", "Processing": return .accentColor
        default: return .secondary
        }
    }

    func copyText(_ value: String) { clipboard.copy(value) }

    func latestFeatureRun() async throws -> RunData? {
        try await client.inspect(root: root, run: "latest").run
    }

    func exportGeoreference(root: String, runID: String, destination: URL) async throws {
        try await client.command(
            root: root, arguments: ["export-gis", "--run", runID, "--output", destination.path], progress: { _ in })
    }

    func exportArtifact(group: String, format: String? = nil, stage: PipelineStage? = nil, options: [String] = []) {
        guard canEdit, let runID = (stage.flatMap { savedArtifactSources[$0] } ?? displayedRun)?.id else { return }
        let name = [group, format, String(runID.prefix(8))].compactMap { $0 }.joined(separator: "-")
        let formatOptions = format.map { ["--format", $0] } ?? []
        let panel = NSSavePanel()
        panel.title = "Export saved run"
        panel.prompt = "Export"
        panel.nameFieldStringValue = "Echo-\(name)"
        panel.message = "Choose a name and location for the new export folder."
        panel.canCreateDirectories = true
        let feature: FileDialogFeature =
            switch group {
            case "cloud": .pointCloudExport
            case "images": .imageExport
            default: .meshExport
            }
        let fallback = URL(fileURLWithPath: root).deletingLastPathComponent()
        guard let destination = fileDialogLocations.choose(panel, for: feature, fallback: fallback) else { return }
        let projectRoot = root
        perform("Exporting \(format?.uppercased() ?? group)…") {
            try await self.client.command(
                root: projectRoot,
                arguments: ["export", group, "--run", runID, "--output", destination.path] + formatOptions + options,
                progress: { _ in })
            NSWorkspace.shared.open(destination)
        }
    }

    func openMap(for photo: Photo? = nil) {
        if let photo {
            selectedPhotoID = photo.id
            if !filteredPhotos.contains(where: { $0.id == photo.id }) {
                query = ""
                selectedSet = "All sets"
                locationFilter = "All images"
            }
        }
        sheet = nil
        destination = .images
        imagesViewMode = .map
    }

    func metadata(for photo: Photo) async throws -> [String: JSONValue] {
        try await client.metadata(root: root, imageID: photo.id)
    }

    func metadataPayload(for photo: Photo, tag: String) async throws -> Data {
        try await client.metadataPayload(root: root, imageID: photo.id, tag: tag)
    }

    var filteredPhotos: [Photo] {
        (inspection?.project.images ?? []).filter { image in
            let matchesQuery =
                query.isEmpty || image.name.localizedCaseInsensitiveContains(query)
                || image.camera.localizedCaseInsensitiveContains(query)
            let matchesSet = selectedSet == "All sets" || image.sets.contains(selectedSet)
            let matchesLocation: Bool
            switch locationFilter {
            case "GPS present": matchesLocation = image.gps != nil
            case "No GPS": matchesLocation = image.gps == nil
            case "Discarded": matchesLocation = image.isDiscarded
            case "Disabled": matchesLocation = !image.enabled
            case "Unplaced": matchesLocation = inspection?.reconstruction?.unplaced.contains(image.id) == true
            default: matchesLocation = true
            }
            return matchesQuery && matchesSet && matchesLocation
        }
    }

    func poll() async {
        while !Task.isCancelled {
            await processingQueue?.refreshHost()
            updateHostJob()
            await pollWorkspace()
            let discoveringImages = isWorking && ["features", "depth"].contains(workingRun?.progress?.stage ?? "")
            try? await Task.sleep(for: .seconds(discoveringImages ? 1 : 3))
        }
    }

    private func pollWorkspace() async {
        guard !root.isEmpty, !refreshing, !renamingProject, !importingPhotos else { return }
        let requestedRoot = root
        let requestedRun = selectedRun
        let requestedArtifact = selectedArtifactID
        let inspectedID = inspection?.run?.id
        let workingID = activeRun?.id
        let files = await client.pollFiles(root: requestedRoot, selectedRun: inspectedID, activeRun: workingID)
        guard requestedRoot == root, requestedRun == selectedRun, requestedArtifact == selectedArtifactID, !refreshing,
            !importingPhotos
        else { return }

        let previous = lastPollRoot == root && lastPollSelection == selectedRun ? lastPollFiles : nil
        let runFilesChanged = previous?.runs != files?.runs
        let needsRecoveryCheck =
            workingID.map { id in
                previous?.progress[id] == files?.progress[id]
                    && (lastRecoveryCheck.map { Date().timeIntervalSince($0) >= 15 } ?? true)
            } ?? false
        guard let files, let previous, inspection != nil,
            previous.project == files.project, previous.imports == files.imports, !runFilesChanged, !needsRecoveryCheck
        else {
            if await loadWorkspace(refreshRuns: runFilesChanged || needsRecoveryCheck || previous == nil) {
                lastPollRoot = requestedRoot
                lastPollSelection = requestedRun
                lastPollFiles = files
                lastRecoveryCheck = Date()
            }
            return
        }

        lastPollFiles = files
        if files.previews != previous.previews { objectWillChange.send() }
        if files.progress != previous.progress {
            lastRecoveryCheck = Date()
            if let id = inspectedID, inspection?.run?.status == "running",
                previous.progress[id] != files.progress[id],
                let progress = WorkspacePollFiles.readProgress(root: root, run: id)
            {
                applyingProgress = true
                inspection?.run?.progress = progress
                applyingProgress = false
                displayedRun?.progress = progress
            }
            if let id = workingID, previous.progress[id] != files.progress[id],
                let progress = WorkspacePollFiles.readProgress(root: root, run: id)
            {
                workingRun?.progress = progress
                telemetry.record(root: root, runID: id, resources: progress.resources)
            }
        }
        if files.events != previous.events, let id = inspectedID,
            let entries = try? await logReader.read(root: requestedRoot, runID: id),
            requestedRoot == root, requestedRun == selectedRun, requestedArtifact == selectedArtifactID
        {
            replaceLogs(entries)
        }
    }

    func reload() async {
        lastPollFiles = nil
        _ = await loadWorkspace(refreshRuns: true)
    }

    private func loadWorkspace(refreshRuns: Bool) async -> Bool {
        guard !root.isEmpty, !refreshing else { return false }
        refreshing = true
        defer {
            refreshing = false
            if pendingArtifactReload {
                pendingArtifactReload = false
                Task { await reload() }
            }
        }
        let requestedRoot = root
        let requestedRun = selectedRun
        let requestedArtifact = selectedArtifactID
        do {
            let cachedRuns = runs
            async let summaries = refreshRuns ? client.runs(root: requestedRoot) : cachedRuns
            let cachedInspection = lastPollRoot == requestedRoot ? inspection : nil
            async let snapshot = client.inspect(root: requestedRoot, run: requestedRun, cached: cachedInspection)
            let result = try await (summaries, snapshot)
            guard requestedRoot == root, requestedRun == selectedRun,
                requestedArtifact == selectedArtifactID, !renamingProject
            else { return false }
            let inspectedRun = result.1.run
            let key = requestedRoot + "/" + (inspectedRun?.id ?? "none")
            let history = result.0.filter { $0.id != inspectedRun?.id && $0.status != "running" }
            let previousHistory = runs.filter { $0.id != inspectedRun?.id && $0.status != "running" }
            if key != savedRunKey || history != previousHistory {
                var previous: [RunData] = []
                for summary in history {
                    if let saved = try? await client.run(root: requestedRoot, id: summary.id) {
                        previous.append(saved)
                    }
                }
                guard requestedRoot == root, requestedRun == selectedRun,
                    requestedArtifact == selectedArtifactID, !renamingProject
                else { return false }
                savedRuns = previous
                savedRunKey = key
            }
            let available = inspectedRun.map { [$0] + savedRuns } ?? savedRuns
            let matching = available.filter { $0.artifactID == requestedArtifact }
            let matchingIDs = Set(matching.map(\.id))
            artifactRuns = result.0.filter { matchingIDs.contains($0.id) }
            var visibleInspection = result.1
            if requestedRun == "latest" {
                if let latest = matching.first {
                    if latest.id != inspectedRun?.id {
                        visibleInspection = try await client.inspect(root: requestedRoot, run: latest.id)
                    }
                } else {
                    visibleInspection = Inspection(
                        projectRoot: result.1.projectRoot, project: result.1.project, run: nil,
                        reconstruction: nil, cloud: nil)
                }
            }
            guard requestedRoot == root, requestedRun == selectedRun,
                requestedArtifact == selectedArtifactID, !renamingProject
            else { return false }
            if let run = visibleInspection.run, requestedRun == "latest" {
                let projectURL = URL(fileURLWithPath: requestedRoot)
                let presentation = SavedArtifactPresentation(current: run, candidates: matching) { path in
                    FileManager.default.fileExists(
                        atPath: projectURL.appendingPathComponent(path).appendingPathComponent("manifest.json").path)
                }
                displayedRun = presentation.run
                retainedStages = presentation.retainedStages
                savedArtifactSources = presentation.sourceRuns
            } else {
                displayedRun = visibleInspection.run
                retainedStages = []
                savedArtifactSources = [:]
            }
            runs = result.0
            let selectOpeningStage = inspection == nil && destination == .images
            if selectOpeningStage,
                let stage = PipelineStage.allCases.last(where: {
                    displayedRun?.artifacts[$0.rawValue] != nil
                        || displayedRun?.artifacts[$0.rawValue + "Preview"] != nil
                })
            {
                selectedStage = stage
            }
            inspection = visibleInspection
            synchronizeOutputMode()
            openingProject = false
            openingError = nil
            if recordedRoot != requestedRoot {
                recentProjects = recentProjectStore.record(path: requestedRoot, name: result.1.project.name)
                recordedRoot = requestedRoot
            }
            if let active = activeRun {
                workingRun =
                    active.id == result.1.run?.id
                    ? result.1.run : try await client.run(root: requestedRoot, id: active.id)
            } else {
                workingRun = nil
                if hostJob == nil {
                    cancelRequested = false
                    cancellationRequestedAt = nil
                }
            }
            updateHostJob()
            let measuredRun = workingRun ?? visibleInspection.run
            telemetry.record(root: requestedRoot, runID: measuredRun?.id, resources: measuredRun?.progress?.resources)
            if let run = visibleInspection.run {
                replaceLogs(try await logReader.read(root: requestedRoot, runID: run.id))
            } else {
                replaceLogs([])
            }
            commands = await commandLog?.entries(root: requestedRoot) ?? []
            commandLogError = await commandLog?.persistenceError(root: requestedRoot)
            if !busy {
                status =
                    visibleInspection.run.map { "\($0.target.capitalized) · \($0.status)" }
                    ?? "No saved runs for \(selectedProjectArtifact.name)."
            }
            return true
        } catch {
            guard requestedRoot == root, requestedRun == selectedRun, requestedArtifact == selectedArtifactID else {
                return false
            }
            status = error.localizedDescription
            openingProject = false
            if inspection == nil { openingError = error.localizedDescription }
            return false
        }
    }

    func openProject() {
        guard canEdit else { return }
        let panel = NSOpenPanel()
        panel.title = "Open Echo project"
        panel.canChooseDirectories = true
        panel.canChooseFiles = true
        panel.allowedContentTypes = [
            .directory, .init(exportedAs: "dev.matthewr.echo.project", conformingTo: .data),
        ]
        guard let url = fileDialogLocations.choose(panel, for: .openProject) else { return }
        open(path: url.path)
    }

    func openProject(at url: URL) {
        guard url.isFileURL, url.pathExtension.lowercased() == "echo" else { return }
        let path = ProjectFileLocation.root(url).standardizedFileURL.path
        if URL(fileURLWithPath: root).standardizedFileURL.path == path { return }
        guard canEdit, !openingProject else {
            errorMessage = "Wait for the current operation to finish before opening another project."
            return
        }
        open(path: path)
    }

    func openRecent(_ project: RecentProject) {
        guard canEdit else { return }
        open(path: project.path)
    }

    func recordDroneProject(_ project: DroneImportProject) {
        recentProjects = recentProjectStore.record(path: project.url.path, name: project.name)
    }

    func openDroneProject(_ project: DroneImportProject) {
        guard canEdit else { return }
        open(path: project.url.path)
    }

    func removeRecent(_ project: RecentProject) {
        if root == ProjectFileLocation.root(URL(fileURLWithPath: project.path)).path, inspection == nil {
            clearProject()
        }
        recentProjects = recentProjectStore.remove(path: project.path)
        openingError = nil
    }

    var canStitchTerrain: Bool {
        canEdit && geographicRun?.artifacts["texture"] != nil
    }

    func stitchTerrain(_ request: TerrainStitchRequest, output: URL) async throws {
        guard canStitchTerrain else {
            throw CLIError(message: "Finish processing a textured mesh before stitching terrain.")
        }
        busy = true
        defer { busy = false }
        try await client.stitchTerrain(request, output: output)
    }

    func showProcessingSettings(for stage: PipelineStage? = nil) {
        settingsSection = stage.map(ProjectSettingsSection.stage) ?? .quality
        sheet = .settings
    }

    func showImageSettings() {
        settingsSection = .images
        sheet = .settings
    }

    func cloneArtifacts(_ project: RecentProject) async throws -> ArtifactStorageInventory {
        try await client.storage(root: project.path)
    }

    func cloneRecent(_ project: RecentProject, name: String, artifacts: [String]) async throws {
        guard canEdit, !openingProject else { throw CLIError(message: "Wait for the current operation to finish.") }
        busy = true
        defer { busy = false }
        let copied = try await client.clone(root: project.path, name: name, artifacts: artifacts)
        recentProjects = recentProjectStore.record(path: copied.project, name: copied.data.name)
        openingError = nil
    }

    func renameRecent(_ project: RecentProject, name: String, renameFolder: Bool = false) async throws {
        guard canEdit, !openingProject else { throw CLIError(message: "Wait for the current operation to finish.") }
        busy = true
        renamingProject = true
        defer {
            busy = false
            renamingProject = false
        }
        let wasOpen =
            !root.isEmpty
            && URL(fileURLWithPath: root).resolvingSymlinksInPath().path
                == ProjectFileLocation.root(URL(fileURLWithPath: project.path)).resolvingSymlinksInPath().path
        let renamed = try await client.rename(root: project.path, name: name, renameFolder: renameFolder)
        if ProjectFileLocation.canonical(renamed.project) == project.path {
            recentProjects = recentProjectStore.rename(path: project.path, name: renamed.data.name)
        } else {
            _ = recentProjectStore.remove(path: project.path)
            recentProjects = recentProjectStore.record(path: renamed.project, name: renamed.data.name)
        }
        if wasOpen {
            root = ProjectFileLocation.root(URL(fileURLWithPath: renamed.project)).path
            recordedRoot = renamed.project
            if let inspection {
                self.inspection = Inspection(
                    projectRoot: renamed.project, project: renamed.data, run: inspection.run,
                    reconstruction: inspection.reconstruction, cloud: inspection.cloud, warnings: inspection.warnings)
            }
            lastPollFiles = nil
        }
        openingError = nil
    }

    func deleteRecent(_ project: RecentProject) {
        guard canEdit, !openingProject else { return }
        busy = true
        openingError = nil
        Task {
            defer { busy = false }
            do {
                guard let data = try await projectForDeletion(project) else { return }
                let alert = NSAlert()
                alert.messageText = "Delete “\(project.name)” from disk?"
                alert.informativeText =
                    "This permanently deletes the entire project folder, including imported photos, saved runs and meshes. This cannot be undone.\n\n\(project.path)"
                alert.alertStyle = .warning
                alert.addButton(withTitle: "Cancel")
                alert.addButton(withTitle: "Delete from Disk").hasDestructiveAction = true
                guard alert.runModal() == .alertSecondButtonReturn else { return }
                let deletingRoot = ProjectFileLocation.root(URL(fileURLWithPath: project.path)).path
                try await client.command(
                    root: project.path, arguments: ["project", "delete", "--confirm", data.id],
                    progress: { _ in })
                removeRecent(project)
                if root == deletingRoot { clearProject() }
            } catch {
                openingError = error.localizedDescription
            }
        }
    }

    func projectForDeletion(_ project: RecentProject) async throws -> ProjectData? {
        let folder = ProjectFileLocation.root(URL(fileURLWithPath: project.path))
        if !FileManager.default.fileExists(atPath: folder.path) {
            removeRecent(project)
            return nil
        }
        guard ProjectFileLocation.manifest(in: folder) != nil else {
            throw CLIError(
                message:
                    "This folder no longer contains an Echo project. Remove it from recents, or use Finder to manage its remaining files."
            )
        }
        return try await client.project(root: project.path)
    }

    func showProjects() {
        guard canEdit else { return }
        clearProject()
    }

    private func clearProject() {
        openingProject = false
        destination = .images
        imagesViewMode = .tiles
        root = ""
        workingRun = nil
        telemetry.record(root: root, runID: nil, resources: nil)
        showsTelemetry = false
        inspection = nil
        displayedRun = nil
        retainedStages = []
        savedRuns = []
        artifactRuns = []
        savedArtifactSources = [:]
        savedRunKey = ""
        runs = []
        replaceLogs([])
        commands = []
        commandLogError = nil
        selectedPhotoID = nil
        openingError = nil
        recordedRoot = ""
    }

    private func open(path: String) {
        root = ProjectFileLocation.root(URL(fileURLWithPath: path)).path
        destination = .images
        imagesViewMode = .tiles
        query = ""
        selectedSet = "All sets"
        locationFilter = "All images"
        selectedRun = "latest"
        selectedPhotoID = nil
        inspection = nil
        displayedRun = nil
        retainedStages = []
        savedRuns = []
        artifactRuns = []
        savedArtifactSources = [:]
        savedRunKey = ""
        runs = []
        workingRun = nil
        telemetry.record(root: root, runID: nil, resources: nil)
        showsTelemetry = false
        replaceLogs([])
        commands = []
        commandLogError = nil
        openingProject = true
        openingError = nil
        Task { await reload() }
    }

    func createProject() {
        guard canEdit, !openingProject else { return }
        newProjectRequest = NewProjectRequest()
    }

    func startProjectFromDrop(_ directories: [URL]) -> Bool {
        guard canEdit, !openingProject, inspection == nil, newProjectRequest == nil else { return false }
        do {
            let request = try NewProjectRequest(directories: directories)
            if request.photoFolders.count == 1, let directory = request.photoFolders.first,
                ProjectFileLocation.manifest(in: directory) != nil
            {
                open(path: directory.path)
            } else {
                newProjectRequest = request
            }
            return true
        } catch {
            errorMessage = error.localizedDescription
            return false
        }
    }

    func chooseQuickStartDirectory() {
        let panel = NSOpenPanel()
        panel.title = "Choose a quick-start project location"
        panel.prompt = "Choose"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.directoryURL = quickStartDirectory ?? fileDialogLocations.startingDirectory(for: .newProject)
        guard panel.runModal() == .OK, let directory = panel.url else { return }
        setQuickStartDirectory(directory)
    }

    func setQuickStartDirectory(_ directory: URL?) {
        fileDialogLocations.setQuickStartDirectory(directory)
        quickStartDirectory = directory
    }

    func createProject(_ request: NewProjectRequest, name: String, at directory: URL) throws {
        guard canEdit, !openingProject else {
            throw CLIError(message: "Wait for the current operation to finish before creating a project.")
        }
        let url = try request.destination(name: name, directory: directory)
        let projectName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        fileDialogLocations.remember(url, for: .newProject)
        newProjectRequest = nil
        perform("Creating project…") {
            try await self.client.command(
                root: nil, arguments: ["project", "init", url.path, "--name", projectName], progress: { _ in })
            self.clearProject()
            self.selectedArtifactID = "default"
            self.query = ""
            self.selectedSet = "All sets"
            self.locationFilter = "All images"
            self.root = url.deletingLastPathComponent().path
            self.selectedRun = "latest"
            self.importingPhotos = !request.photoFolders.isEmpty
            defer { self.importingPhotos = false }
            for entry in request.imageSets {
                let setName = entry.setName.trimmingCharacters(in: .whitespacesAndNewlines)
                self.status = "Importing image set \(setName)…"
                self.photoImportProgress = nil
                try await self.executeCommand(["images", "import", entry.directory.path, "--set", setName])
            }
            if request.importFromPhone {
                self.showsMobileReceiver = true
            }
        }
    }

    func importDronePhotos(into target: DroneImportTarget, operation: () async throws -> Int) async throws -> Int {
        guard canEdit, root == target.root, inspection?.project.id == target.projectID else {
            throw CLIError(message: "Reopen \(target.name) and retry when the project is available for editing.")
        }
        busy = true
        importingPhotos = true
        photoImportProgress = nil
        status = "Importing drone photos…"
        defer {
            importingPhotos = false
            busy = false
        }
        let result: Result<Int, Error>
        do {
            result = .success(try await operation())
            selectedSet = "All sets"
            status = "Drone import finished."
        } catch {
            result = .failure(error)
            status = "Drone import stopped."
        }
        await reload()
        return try result.get()
    }

    func importPhotos() {
        guard canEdit, inspection != nil else { return }
        let panel = NSOpenPanel()
        panel.title = "Import a photo folder"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        guard let url = fileDialogLocations.choose(panel, for: .importPhotos) else { return }
        importPhotos(from: url)
    }

    func importPhotos(from directory: URL) {
        guard canEdit, inspection != nil else { return }
        perform("Importing photos…") {
            self.importingPhotos = true
            defer { self.importingPhotos = false }
            try await self.executeCommand(["images", "import", directory.path, "--set", directory.lastPathComponent])
        }
    }

    func choosePhotoFolders() -> PhotoFolderImportRequest? {
        guard canEdit, let project = inspection?.project else { return nil }
        let panel = NSOpenPanel()
        panel.title = "Add photo sets from folders"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = true
        guard fileDialogLocations.choose(panel, for: .importPhotos) != nil else { return nil }
        do {
            return try PhotoFolderImportRequest(directories: panel.urls, projectRoot: root, projectName: project.name)
        } catch {
            errorMessage = error.localizedDescription
            return nil
        }
    }

    func importPhotoFolders(_ request: PhotoFolderImportRequest, completion: @escaping ([String]) -> Void = { _ in }) {
        guard canEdit, inspection != nil, root == request.projectRoot else { return }
        let validSets =
            !request.entries.isEmpty
            && request.entries.allSatisfy {
                !$0.setName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            }
        guard validSets else { return }
        perform("Importing photo sets…") {
            self.importingPhotos = true
            defer { self.importingPhotos = false }
            for entry in request.entries {
                self.photoImportProgress = nil
                try await self.executeCommand(["images", "import", entry.directory.path, "--set", entry.setName])
            }
            let project = try await self.client.project(root: request.projectRoot)
            let sets = Set(request.entries.map(\.setName))
            completion(project.images.filter { !sets.isDisjoint(with: $0.sets) }.map(\.id))
        }
    }

    func createPhotoSet(name: String, imageIDs: [String], completion: @escaping () -> Void) {
        let trimmedName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard canEdit, !trimmedName.isEmpty, !imageIDs.isEmpty else { return }
        perform("Creating photo set…") {
            for id in Set(imageIDs).sorted() {
                try await self.executeCommand(["sets", "assign", id, "--set", trimmedName])
            }
            completion()
        }
    }

    func renamePhotoSet(_ oldName: String, to name: String) async throws {
        guard canEdit, !openingProject else { throw CLIError(message: "Wait for the current operation to finish.") }
        let newName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !newName.isEmpty else { throw CLIError(message: "Enter a set name.") }
        busy = true
        defer { busy = false }
        try await executeCommand(["sets", "rename", oldName, "--name", newName])
        if selectedSet == oldName { selectedSet = newName }
        await reload()
        status = "Image set renamed."
    }

    func removePhotoSet(_ name: String) async throws {
        guard canEdit, !openingProject else { throw CLIError(message: "Wait for the current operation to finish.") }
        busy = true
        defer { busy = false }
        try await executeCommand(["sets", "remove", name])
        if selectedSet == name { selectedSet = "All sets" }
        await reload()
        status = "Image set removed. Photos kept in the project."
    }

    func removeArtifact(_ id: String) {
        guard canEdit, id != "default" else { return }
        var catalog = projectCatalog
        guard catalog.artifacts.contains(where: { $0.id == id }) else { return }
        catalog.artifacts.removeAll { $0.id == id }
        save(catalog: catalog)
    }

    var canRunGroups: Bool {
        canRunArtifact(selectedArtifactID)
    }

    func canRunArtifact(_ artifactID: String) -> Bool {
        guard canEdit, let project = inspection?.project else { return false }
        let selectedIDs = project.catalog?.artifacts.first { $0.id == artifactID }?.imageIds.map { Set($0) }
        return project.images.lazy.filter { $0.enabled && (selectedIDs?.contains($0.id) ?? true) }.prefix(2).count == 2
    }

    func start(group: PipelineGroup) {
        guard canRunGroups else { return }
        start(through: group.target)
    }

    func start(through stage: PipelineStage? = nil) {
        guard canEdit else { return }
        guard synchronizeOutputMode() else { return }
        selectedRun = "latest"
        var arguments = [
            "run", "start", "--target", (stage ?? selectedStage).rawValue,
            "--events", processingQueue?.host == nil ? "none" : "ndjson",
        ]
        if selectedArtifactID != "default" {
            arguments += ["--artifact", selectedArtifactID]
        }
        if UserDefaults.standard.bool(forKey: "echo.alpha.sceneGraph") {
            arguments.append("--alpha-scene-graph")
        }
        if processingQueue?.host != nil {
            submitToHost(Array(arguments.dropFirst(2)))
        } else {
            execute("Processing saved inputs…", arguments)
        }
    }

    func resume() {
        guard canResume, let run = inspection?.run else { return }
        guard synchronizeOutputMode() else { return }
        if processingQueue?.host != nil {
            submitToHost(["--run", run.id, "--events", "ndjson"])
        } else {
            execute("Resuming saved run…", ["run", "resume", run.id, "--events", "none"])
        }
    }

    private func submitToHost(_ arguments: [String]) {
        guard let host = processingQueue?.host, let project = inspection?.project else { return }
        let path = root
        perform("Submitting to Echo Host…") {
            try await host.submit(
                id: UUID().uuidString, root: path, projectID: project.id,
                revision: project.revision, arguments: arguments)
            self.updateHostJob()
        }
    }

    func setHostPaused(_ paused: Bool) {
        guard let id = hostJob?.id else { return }
        Task {
            do {
                try await processingQueue?.control(paused ? "pause" : "resume", id: id)
                updateHostJob()
            } catch {
                errorMessage = error.localizedDescription
            }
        }
    }

    func cancel() {
        let run = activeRun
        let path = root
        let jobID = hostJob?.id
        guard run != nil || jobID != nil else { return }
        cancelRequested = true
        cancellationRequestedAt = Date()
        Task {
            do {
                if let jobID {
                    try await processingQueue?.control("cancel", id: jobID)
                    updateHostJob()
                } else if let run {
                    try await client.command(root: path, arguments: ["run", "cancel", run.id], progress: { _ in })
                }
                status = "Stop requested. Checking worker state…"
                await reload()
            } catch {
                cancelRequested = false
                cancellationRequestedAt = nil
                errorMessage = error.localizedDescription
            }
        }
    }

    func stopForTermination() async throws {
        quitting = true
        defer { quitting = false }
        if processingQueue?.host != nil {
            status = "Waiting for local operations to finish…"
            while busy || processingQueue?.running == true { try await Task.sleep(for: .milliseconds(150)) }
            return
        }
        status = "Stopping processing before quitting…"
        try await processingQueue?.stop()
        var requested = Set<String>()
        while true {
            let active = root.isEmpty ? [] : try await client.runs(root: root).filter { $0.status == "running" }
            for run in active where !requested.contains(run.id) {
                do {
                    try await client.command(root: root, arguments: ["run", "cancel", run.id], progress: { _ in })
                    requested.insert(run.id)
                    cancelRequested = true
                    cancellationRequestedAt = Date()
                } catch {
                    // The job can finish between listing it and requesting cancellation.
                    let current = try await client.runs(root: root)
                    if current.contains(where: { $0.id == run.id && $0.status == "running" }) { throw error }
                }
            }
            // busy covers startup before a run is saved, and waiting for our CLI process to exit.
            if !busy && active.isEmpty { return }
            try await Task.sleep(for: .milliseconds(250))
        }
    }

    var canApplyPhotoTrimming: Bool {
        guard canEdit, let preview = photoTrimmingPreview, let project = inspection?.project else { return false }
        return preview.duplicateCount > 0 && preview.revision == project.revision && preview.projectId == project.id
    }

    func previewPhotoTrimming() {
        let options = photoTrimmingOptions
        perform("Previewing similar photos…") {
            let result = try await self.client.photoTrimming(root: self.root, options: options, applyRevision: nil)
            self.photoTrimmingPreview = result.plan
        }
    }

    func trimSimilarPhotos() {
        guard canApplyPhotoTrimming, let preview = photoTrimmingPreview else { return }
        let options = photoTrimmingOptions
        perform("Trimming similar photos…") {
            _ = try await self.client.photoTrimming(root: self.root, options: options, applyRevision: preview.revision)
            self.photoTrimmingPreview = nil
        }
    }

    func setEnabled(_ photo: Photo, enabled: Bool) {
        if enabled && photo.isDiscarded {
            execute("Restoring photo…", ["images", "restore", photo.id])
            return
        }
        requestEdit("Change processing images?", from: .features) {
            self.execute("Updating image…", ["images", "enable", photo.id, "--value", String(enabled)])
        }
    }

    func excludePhotos(_ photos: [Photo]) {
        let ids = photos.filter(\.enabled).map(\.id).sorted()
        guard !ids.isEmpty else { return }
        requestEdit("Exclude selected photos from processing?", from: .features) {
            self.execute("Excluding photos…", ["images", "enable"] + ids + ["--value", "false"])
        }
    }

    func deletePhotos(_ photos: [Photo]) {
        guard canEdit, let project = inspection?.project, !photos.isEmpty else { return }
        let projectRoot = root
        let ids = Set(photos.map(\.id))
        let title = ids.count == 1 ? "Delete photo?" : "Delete \(ids.count) photos?"
        let message =
            "Delete the selection from this project’s input dataset? Photos outside the project are unaffected. "
            + "Echo keeps files referenced by saved runs."
        pendingChange = ProjectEditRequest(
            title: title,
            message: message,
            apply: {
                guard self.root == projectRoot else { return }
                self.perform("Deleting project photos…") {
                    try await self.executeCommand(["images", "delete"] + ids.sorted() + ["--confirm", project.id])
                    if let selected = self.selectedPhotoID, ids.contains(selected) { self.selectedPhotoID = nil }
                }
            }, actionTitle: "Delete", destructive: true)
    }

    func save(gpsPolygons: [GpsPolygon], completion: @escaping @MainActor () -> Void) {
        perform("Saving GPS crop polygons…") {
            try await self.client.importValue(root: self.root, command: "gps-polygons", value: gpsPolygons)
            completion()
        }
    }

    func save(settings: ProcessingSettings) {
        perform("Saving processing settings…") {
            if self.selectedArtifactID == "default" && self.selectedProjectArtifact.settings == nil {
                try await self.client.importValue(root: self.root, command: "config", value: settings)
            } else {
                var catalog = self.projectCatalog
                guard let index = catalog.artifacts.firstIndex(where: { $0.id == self.selectedArtifactID }) else {
                    return
                }
                catalog.artifacts[index].settings = settings
                try await self.client.importValue(root: self.root, command: "project-catalog", value: catalog)
            }
        }
    }

    func resetProcessingSettings(completion: @escaping @MainActor (ProcessingSettings) -> Void) {
        perform("Resetting processing settings…") {
            try await self.client.command(root: self.root, arguments: ["config", "reset"], progress: { _ in })
            let project = try await self.client.project(root: self.root)
            self.photoTrimmingOptions = PhotoTrimmingOptions()
            completion(project.settings)
        }
    }

    func save(catalog: ProjectCatalog, completion: @escaping @MainActor () -> Void = {}) {
        perform("Saving project artefacts…") {
            try await self.client.importValue(root: self.root, command: "project-catalog", value: catalog)
            if !catalog.artifacts.contains(where: { $0.id == self.selectedArtifactID }) {
                self.selectedArtifactID = "default"
            }
            completion()
        }
    }

    func save(hint: ImageHint) {
        requestEdit("Change reconstruction hints?", from: .matching) {
            self.perform("Saving image hint…") {
                try await self.client.importValue(root: self.root, command: "hints", value: [hint])
            }
        }
    }

    func disable(hint: ImageHint) {
        requestEdit("Disable this hint?", from: .matching) {
            self.execute("Disabling hint…", ["hints", "disable", hint.id])
        }
    }

    private func requestEdit(_ title: String, from stage: PipelineStage, action: @escaping () -> Void) {
        guard canEdit else { return }
        guard inspection?.run != nil else {
            action()
            return
        }
        pendingChange = ProjectEditRequest(
            title: title, message: ProcessingImpact().warning(from: stage), apply: action)
    }

    func applyPendingEdit() {
        let action = pendingChange?.apply
        pendingChange = nil
        action?()
    }

    func objectMask(run: String, photo: String) async throws -> ObjectMaskResult {
        try await client.objectMask(root: root, run: run, photo: photo)
    }

    func processingForecast() async -> ProcessingForecast? {
        guard let inspection else { return nil }
        let project = inspection.project.selectingArtifact(selectedArtifactID)
        let history = savedRuns + (inspection.run.map { [$0] } ?? [])
        return await ProcessingForecast.load(
            project: project, root: root, runs: history.filter { $0.artifactID == selectedArtifactID }, client: client)
    }

    func loadStorage() {
        perform("Inspecting generated files…") {
            self.storageInventory = try await self.client.storage(root: self.root)
        }
    }

    func prepareDeletion(kind: ArtifactDeletionKind, artifact: String? = nil) {
        let projectRoot = root
        perform("Preparing deletion preview…") {
            let selection: ArtifactDeletionSelection
            switch kind {
            case .unused:
                selection = .unused(retaining: try await self.cleanupRetainedRuns(root: projectRoot))
            case .artifact:
                guard let artifact else { throw CLIError(message: "Select an artifact to delete.") }
                selection = .artifact(artifact)
            case .allGenerated:
                selection = .allGenerated
            }
            let reviewedSelection = selection
            let plan = try await self.client.deletionPlan(root: projectRoot, selection: reviewedSelection)
            let logCutoff = try plan.logCutoffDate
            self.pendingChange = ProjectEditRequest(
                title: plan.kind.title,
                message: plan.warning,
                apply: {
                    guard self.root == projectRoot else { return }
                    self.perform("Deleting generated results…") {
                        let arguments =
                            ["storage", "delete", "--confirm", plan.token]
                            + reviewedSelection.arguments
                        try await self.client.command(root: projectRoot, arguments: arguments, progress: { _ in })
                        if let logCutoff {
                            try await self.commandLog?.prune(root: projectRoot, before: logCutoff)
                        }
                        self.selectedRun = "latest"
                        self.savedRunKey = ""
                        self.storageInventory = try await self.client.storage(root: projectRoot)
                    }
                }, actionTitle: plan.kind.actionTitle, destructive: true)
        }
    }

    private func cleanupRetainedRuns(root: String) async throws -> [String] {
        let summaries = try await client.runs(root: root)
        guard let latest = summaries.first else { return [] }
        let current = try await client.run(root: root, id: latest.id)
        var candidates: [RunData] = []
        for saved in summaries.dropFirst() {
            candidates.append(try await client.run(root: root, id: saved.id))
        }
        let project = URL(fileURLWithPath: root)
        let presentation = SavedArtifactPresentation(current: current, candidates: candidates) { path in
            FileManager.default.fileExists(
                atPath: project.appendingPathComponent(path).appendingPathComponent("manifest.json").path)
        }
        return Array(Set([current.id] + presentation.sourceRuns.values.map(\.id))).sorted()
    }

    func reset(from stage: PipelineStage) {
        guard canEdit else { return }
        pendingChange = ProjectEditRequest(
            title: "Reset from \(stage.shortTitle)?",
            message: ProcessingImpact().warning(from: stage)
                + " This affects all artefacts in the project. The next run reuses earlier checkpoints and rebuilds these stages. No files are deleted.",
            apply: {
                self.execute("Resetting stages…", ["pipeline", "reset", "--from", stage.rawValue])
            }, actionTitle: "Reset stages")
    }

    func showArtifact(_ stage: PipelineStage) {
        selectedStage = stage
    }

    func revealArtifact(_ stage: PipelineStage) {
        guard let path = displayedRun?.artifacts[stage.rawValue] else { return }
        NSWorkspace.shared.open(URL(fileURLWithPath: root).appendingPathComponent(path))
    }

    private func execute(_ title: String, _ arguments: [String]) {
        perform(title) { try await self.executeCommand(arguments) }
    }

    private func executeCommand(_ arguments: [String]) async throws {
        let progress = CLIProgressBuffer { [weak self] lines in self?.receive(lines) }
        defer { progress.flush() }
        try await client.command(root: root, arguments: arguments, progress: { progress.append($0) })
    }

    private func perform(_ title: String, operation: @escaping @MainActor () async throws -> Void) {
        guard canEdit else { return }
        let enabledBefore = inspection?.project.images.filter(\.enabled).count ?? 0
        busy = true
        photoImportProgress = nil
        errorMessage = nil
        status = title
        Task {
            do {
                try await operation()
                status = hostJob == nil ? "Completed." : "Echo Host will continue processing after you quit."
            } catch is CancellationError {
                status = "Processing stopped. Saved results are still available."
            } catch {
                status = "Operation stopped. Completed artifacts are retained."
                if !quitting { errorMessage = error.localizedDescription }
            }
            busy = false
            await reload()
            if title == "Saving processing settings…", errorMessage == nil { status = "Processing settings saved." }
            if title == "Resetting processing settings…", errorMessage == nil {
                status = "Processing settings reset to defaults."
            }
            if title == "Trimming similar photos…", errorMessage == nil {
                let enabled = inspection?.project.images.filter(\.enabled).count ?? 0
                let trimmed = max(0, enabledBefore - enabled)
                let result =
                    trimmed == 0
                    ? "Similar photos: no additional duplicates found." : "Similar photos: \(trimmed) discarded."
                status =
                    "\(result) \(enabled) photos enabled. Press Process to use this selection; Resume keeps the saved run’s selection."
            }
        }
    }

    private func replaceLogs(_ entries: [RunLogEntry]) {
        guard logs != entries else { return }
        logIDs = Set(entries.map(\.id))
        logs = entries
    }

    private func receive(_ lines: [String]) {
        var message: String?
        var added: [RunLogEntry] = []
        for line in lines {
            guard let data = line.data(using: .utf8),
                let record = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
            else { continue }
            if let progress = try? JSONDecoder().decode(PhotoImportProgress.self, from: data), progress.isImportEvent {
                photoImportProgress = progress
                message = progress.detail
                continue
            }
            if let name = record["name"] as? String { message = "Imported \(name)" }
            if let entry = eventFormatter.entry(from: data) {
                message = entry.message
                if selectedRun == "latest" || selectedRun == inspection?.run?.id {
                    if logIDs.insert(entry.id).inserted { added.append(entry) }
                }
            }
        }
        if let message, status != message { status = message }
        if !added.isEmpty { logs.append(contentsOf: added) }
    }
}
