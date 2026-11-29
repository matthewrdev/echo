import CoreLocation
import CoreWLAN
import EchoDiagnostics
import EchoDrone
import EchoQuickTransfer
import EchoRendering
import SwiftUI

@main
struct EchoApplication: App {
    @NSApplicationDelegateAdaptor(EchoApplicationDelegate.self) private var appDelegate
    @StateObject private var workspace: WorkspaceViewModel
    @StateObject private var artifacts: ArtifactViewModel
    @StateObject private var runtimeInfo: RuntimeInfoViewModel
    @StateObject private var wirelessDroneImport: WirelessDroneImportModel
    @State private var showsWirelessDroneImport = false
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
        let logger = ConsoleEchoLogger(subsystem: "dev.matthewr.echo")
        let defaults = UserDefaults.standard
        let droneIdentity = defaults.string(forKey: "echo.dji.installIdentity") ?? UUID().uuidString.lowercased()
        defaults.set(droneIdentity, forKey: "echo.dji.installIdentity")
        let wirelessDroneImport = WirelessDroneImportModel(
            bluetooth: DJIBluetoothConnection(identity: droneIdentity, logger: logger),
            wifi: QuickTransferWiFiConnection(
                network: DesktopDroneWiFiNetwork(
                    radio: DesktopDroneWiFiRadio(
                        client: CWWiFiClient(), queue: DispatchQueue(label: "echo.drone.wifi"), logger: logger),
                    location: CLLocationManager(), logger: logger), logger: logger),
            session: DJIPhotoSession(
                transport: DJIUDPConnection(logger: logger), identity: droneIdentity, logger: logger),
            downloader: DJIPhotoDownloader(),
            downloads: WirelessDroneDownloadStore(
                files: .default, root: FileManager.default.temporaryDirectory, reader: DroneSourceReader()),
            logger: logger)
        _wirelessDroneImport = StateObject(wrappedValue: wirelessDroneImport)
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
        appDelegate.isImportingDrone = { [weak droneImport, weak wirelessDroneImport] in
            droneImport?.busy == true || wirelessDroneImport?.busy == true
        }
        appDelegate.termination = ApplicationTerminationCoordinator(
            work: workspace, confirmation: NativeQuitConfirmation())
    }

    var body: some Scene {
        Window("Projects", id: "echo") {
            WorkspaceView(
                workspace: workspace, artifacts: artifacts, droneImport: droneImport,
                showWirelessDroneImport: { showsWirelessDroneImport = true },
                showRuntimeInfo: { showsRuntimeInfo = true },
                canReceiveFromPhone: canReceiveFromPhone,
                showMobileReceiver: { showsMobileReceiver = true }
            )
            .disclosureGroupStyle(ClickableDisclosureStyle())
            .sheet(isPresented: $showsRuntimeInfo) { RuntimeInfoView(model: runtimeInfo) }
            .sheet(isPresented: $showsWirelessDroneImport, onDismiss: wirelessDroneImport.reset) {
                WirelessDroneImportView(model: wirelessDroneImport, imports: droneImport, workspace: workspace)
            }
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
                Button("Import from DJI over Wi-Fi…") { showsWirelessDroneImport = true }
                    .disabled(droneImport.busy || wirelessDroneImport.busy || workspace.busy)
                Button("Build Terrain from Input…") { showsTerrainInput = true }
            }
        }
    }

    private var canReceiveFromPhone: Bool {
        workspace.inspection != nil && workspace.canEdit && !mobileReceiver.running
    }
}
