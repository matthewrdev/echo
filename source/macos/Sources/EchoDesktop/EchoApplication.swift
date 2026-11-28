import EchoDrone
import EchoRendering
import SwiftUI

@main
struct EchoApplication: App {
    @NSApplicationDelegateAdaptor(EchoApplicationDelegate.self) private var appDelegate
    @StateObject private var workspace: WorkspaceViewModel
    @StateObject private var artifacts: ArtifactViewModel
    @StateObject private var runtimeInfo: RuntimeInfoViewModel
    @StateObject private var droneImport: DroneImportViewModel
    @StateObject private var mobileReceiver: MobileReceiverModel
    @State private var showsMobileReceiver = false
    private let terrainCLI: CLIClient
    @State private var showsTerrainInput = false
    @State private var showsRuntimeInfo = false
    @State private var showsAttribution = false

    init() {
        let options = LaunchOptions(arguments: CommandLine.arguments, bundle: .main)
        _mobileReceiver = StateObject(wrappedValue: MobileReceiverModel(executable: options.cli))
        let commandLog = CLICommandLog()
        let cli = ProcessCLIClient(executable: options.cli, commandLog: commandLog)
        terrainCLI = cli
        let projects = CLIProjectClient(cli: cli, traces: PackedTraceReader())
        let droneImport = DroneImportViewModel(
            service: DroneImportService(cli: cli, reader: DroneSourceReader(), grouping: DroneImportGrouping()))
        _droneImport = StateObject(wrappedValue: droneImport)
        _runtimeInfo = StateObject(
            wrappedValue: RuntimeInfoViewModel(
                cli: cli,
                native: NativeRuntimeInfo(bundle: .main, processorURL: options.cli), clipboard: SystemTextClipboard()))
        let json = ArtifactJSONReader()
        let reader = SavedArtifactReader(
            scenes: NativeSceneFactory(), images: ArtifactImageRenderer(), glb: GlbAssetReader(),
            featureMatches: FeatureMatchIndexer(json: json),
            depths: SavedDepthArtifactReader(maps: DepthMapReader(), images: ArtifactImageRenderer(), json: json),
            fusion: SavedFusionArtifactReader(json: json, scenes: NativeSceneFactory()), json: json)
        let formatter = RunEventFormatter()
        let workspace = WorkspaceViewModel(
            client: projects, project: options.project, logReader: RunLogReader(formatter: formatter),
            eventFormatter: formatter, recentProjectStore: UserDefaultsRecentProjectStore(defaults: .standard),
            clipboard: SystemTextClipboard(), commandLog: commandLog,
            projectThumbnails: ProjectThumbnailLoader(scenes: NativeSceneFactory(), json: json, glb: GlbAssetReader()),
            fileDialogLocations: FileDialogLocations(defaults: .standard))
        _workspace = StateObject(wrappedValue: workspace)
        _artifacts = StateObject(wrappedValue: ArtifactViewModel(reader: reader))
        appDelegate.isImportingDrone = { [weak droneImport] in droneImport?.busy == true }
        appDelegate.termination = ApplicationTerminationCoordinator(
            work: workspace, confirmation: NativeQuitConfirmation())
    }

    var body: some Scene {
        Window("Projects", id: "echo") {
            WorkspaceView(
                workspace: workspace, artifacts: artifacts, droneImport: droneImport,
                showRuntimeInfo: { showsRuntimeInfo = true },
                canReceiveFromPhone: canReceiveFromPhone,
                showMobileReceiver: { showsMobileReceiver = true }
            )
            .disclosureGroupStyle(ClickableDisclosureStyle())
            .sheet(isPresented: $showsRuntimeInfo) { RuntimeInfoView(model: runtimeInfo) }
            .sheet(isPresented: $showsTerrainInput) { TerrainInputView(cli: terrainCLI) }
            .sheet(isPresented: $showsMobileReceiver) {
                MobileReceiverView(model: mobileReceiver, project: workspace.root)
            }
            .sheet(isPresented: $showsAttribution) { AttributionView() }
        }
        .defaultSize(width: 1500, height: 960)
        .commands {
            CommandGroup(replacing: .appInfo) {
                Button("About Echo…") { showsRuntimeInfo = true }
                Button("Dependencies & Attribution…") { showsAttribution = true }
            }
            CommandGroup(replacing: .newItem) {
                Button("New Project…") { workspace.createProject() }.keyboardShortcut("n")
                Button("Open Project…") { workspace.openProject() }.keyboardShortcut("o")
                Button("Receive from iPhone…") { showsMobileReceiver = true }
                    .disabled(!canReceiveFromPhone)
                Button("Build Terrain from Input…") { showsTerrainInput = true }
            }
        }
    }

    private var canReceiveFromPhone: Bool {
        workspace.inspection != nil && workspace.canEdit && !mobileReceiver.running
    }
}
