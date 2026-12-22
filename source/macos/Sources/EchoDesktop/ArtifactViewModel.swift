import EchoRendering
import Foundation

@MainActor
final class ArtifactViewModel: ObservableObject {
    private let reader: ArtifactReader
    private var generation = UUID()
    private var loadTask: Task<ArtifactPresentation, Error>?
    private var pendingPreviewRefresh = false
    private var root: URL?
    private var run: RunData?
    private var requestedMatch: FeatureMatchLink?
    private var presentedMode = ""
    private var presentedUnit: ArtifactUnit?
    @Published var selectedMatchIndex: Int?
    private var stage = PipelineStage.alignment

    @Published var units: [ArtifactUnit] = []
    @Published var selectedUnit = ""
    @Published var mode = "Cameras"
    @Published var slice = 0.5
    @Published var automaticPointDetail = true
    @Published var pointPercentage = 25.0
    @Published var depthAgreementPercentage = 0.0
    @Published var sparsePointDetail = SparsePointDetail.automatic
    @Published var sparsePointPercentage = 100.0
    @Published var allSparseErrors = true
    @Published var maximumSparseError = 2.0
    @Published var loading = false
    @Published var presentation: ArtifactPresentation?
    @Published var error: String?

    init(reader: ArtifactReader) { self.reader = reader }

    var pointLimit: Int {
        CloudDisplayDetail.maximumPointLimit * Int(pointPercentage.rounded()) / 100
    }

    func photoFeatures(root: String, run: RunData, photoID: String) async throws -> FeaturePresentation? {
        let root = URL(fileURLWithPath: root)
        let units = try await reader.units(root: root, run: run, stage: .features)
        guard let unit = units.first(where: { $0.imageIDs.contains(photoID) }) else { return nil }
        return try await reader.load(root: root, run: run, stage: .features, unit: unit, mode: "", slice: 0).features
    }

    var modes: [String] {
        switch stage {
        case .alignment: return []
        case .cloud: return run?.artifacts["semantics"] == nil ? [] : ["Points", "Semantics"]
        case .depth: return ["Depth", "Confidence", "Semantics"]
        case .fusion: return FusionViewMode.allCases.map(\.rawValue)
        case .texture:
            let standard = ["Textured model", "Atlas", MeshViewMode.density.rawValue, MeshViewMode.holes.rawValue]
            guard let root, let artifact = run?.artifacts["texture"] else { return standard }
            let manifest = root.appendingPathComponent(artifact).appendingPathComponent("tiles.json")
            return FileManager.default.fileExists(atPath: manifest.path) ? standard + ["Scene graph"] : standard
        case .mesh:
            return MeshViewMode.allCases.filter { $0 != .density || run?.artifacts["texture"] != nil }.map(\.rawValue)
                + ["Semantics"]
        case .export:
            let standard = MeshViewMode.allCases.map(\.rawValue)
            guard let root, let artifact = run?.artifacts["export"] else { return standard }
            let manifest = root.appendingPathComponent(artifact).appendingPathComponent("lod/guide-tiles.json")
            return FileManager.default.fileExists(atPath: manifest.path) ? standard + ["Scene graph"] : standard
        default: return []
        }
    }

    func configure(root: String, run: RunData?, stage: PipelineStage, preferredPhotoID: String? = nil) async {
        let sameSelection = self.root?.path == root && self.run?.id == run?.id && self.stage == stage
        if sameSelection, loading, stage == .alignment || stage == .fusion {
            // Finish a large snapshot instead of cancelling it every time a newer
            // preview arrives. Then jump straight to the latest available snapshot.
            self.run = run
            pendingPreviewRefresh = true
            return
        }
        pendingPreviewRefresh = false
        let previousUnit = units.first { $0.id == selectedUnit }
        let previousMatching = self.run?.artifacts["matching"]
        let request = UUID()
        generation = request
        loadTask?.cancel()
        loading = false
        error = nil
        self.root = URL(fileURLWithPath: root)
        self.run = run
        self.stage = stage
        if !sameSelection {
            mode = modes.first ?? ""
            units = []
            selectedUnit = ""
            presentation = nil
        }
        guard let run else {
            error = "Start a processing run to create saved artifacts."
            return
        }
        do {
            let found = try await reader.units(root: self.root!, run: run, stage: stage)
            guard generation == request else { return }
            if units != found { units = found }
            if stage == .matching, let requestedMatch {
                selectedUnit = requestedMatch.unitID
                selectedMatchIndex = requestedMatch.matchIndex
                self.requestedMatch = nil
            } else if !sameSelection, stage == .features || stage == .depth,
                let preferredPhotoID, let unit = units.first(where: { $0.imageIDs.contains(preferredPhotoID) })
            {
                selectedUnit = unit.id
                selectedMatchIndex = nil
            } else if !units.contains(where: { $0.id == selectedUnit }) {
                selectedUnit = units.first?.id ?? ""
                selectedMatchIndex = nil
            }
            // New checkpoints extend the browser without replacing the
            // photograph or pair that the user is inspecting.
            let currentUnit = units.first { $0.id == selectedUnit }
            let unchangedFeature =
                stage == .features && presentation?.features?.photo.id == selectedUnit
                && previousMatching == run.artifacts["matching"]
            let unchangedDepth =
                stage == .depth && presentation?.depthImage?.identity == currentUnit?.file.path
                && presentedMode == mode
            let unchangedMatch = stage == .matching && presentation?.matches != nil && presentedUnit == currentUnit
            let unchangedPresentation = unchangedFeature || unchangedDepth || unchangedMatch
            if sameSelection, presentation != nil, previousUnit == currentUnit, unchangedPresentation {
                return
            }
            await load()
        } catch { self.error = error.localizedDescription }
    }

    func requestMatch(_ link: FeatureMatchLink) { requestedMatch = link }

    func selectUnit(_ id: String) {
        selectedMatchIndex = nil
        selectedUnit = id
        Task { await load() }
    }

    func selectMode(_ value: String) {
        if stage == .fusion, let axis = FusionViewMode(selection: value).axis,
            let preferred = presentation?.fusion?.preferredSlices[axis]
        {
            slice = preferred
        }
        mode = value
        Task { await load() }
    }

    func cancelLoading() {
        pendingPreviewRefresh = false
        generation = UUID()
        loadTask?.cancel()
        loadTask = nil
        loading = false
    }

    func load() async {
        guard let root, let run else { return }
        pendingPreviewRefresh = false
        let request = UUID()
        generation = request
        loading = true
        error = nil
        loadTask?.cancel()
        let reader = self.reader
        let stage = self.stage
        let unit = units.first { $0.id == selectedUnit }
        let mode = self.mode
        let slice = self.slice
        let cloudDetail: CloudDisplayDetail = automaticPointDetail ? .automatic : .pointLimit(pointLimit)
        let cloudMinimumSupport = depthAgreementPercentage / 100
        let sparseOptions = SparseDisplayOptions(
            detail: sparsePointDetail.displayDetail(percentage: sparsePointPercentage),
            maximumReprojectionError: allSparseErrors ? nil : maximumSparseError)
        let task = Task {
            try await reader.load(
                root: root, run: run, stage: stage, unit: unit, mode: mode, slice: slice,
                cloudDetail: cloudDetail, cloudMinimumSupport: cloudMinimumSupport, sparseOptions: sparseOptions)
        }
        loadTask = task
        do {
            let value = try await task.value
            guard generation == request else { return }
            presentation = value
            presentedMode = mode
            presentedUnit = unit
        } catch is CancellationError {
            guard generation == request else { return }
        } catch {
            guard generation == request else { return }
            self.error = error.localizedDescription
            presentation = nil
        }
        loading = false
        if pendingPreviewRefresh {
            Task { [weak self] in
                guard let self, self.generation == request, self.pendingPreviewRefresh else { return }
                await self.load()
            }
        }
    }
}
