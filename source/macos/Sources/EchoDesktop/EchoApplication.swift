import CoreLocation
import CoreWLAN
import EchoDiagnostics
import EchoDrone
import EchoMaps
import EchoMobile
import EchoQuickTransfer
import EchoRendering
import SwiftUI

#if ECHO_ANSIGHT
    import Ansight
#endif

@main
struct EchoApplication: App {
    @Environment(\.openWindow) private var openWindow
    @NSApplicationDelegateAdaptor(EchoApplicationDelegate.self) private var appDelegate
    @StateObject private var workspace: WorkspaceViewModel
    @StateObject private var artifacts: ArtifactViewModel
    @StateObject private var runtimeInfo: RuntimeInfoViewModel
    @StateObject private var wirelessDroneImport: WirelessDroneImportModel
    @State private var showsWirelessDroneImport = false
    @StateObject private var droneImport: DroneImportViewModel
    @StateObject private var mobileReceiver: MobileReceiverModel
    @StateObject private var terrainSources: TerrainSourceLibrary
    @State private var showsRuntimeInfo = false
    @State private var showsFlightComparison = false
    @State private var showsAttribution = false
    private let modelWindows: StandaloneModelWindows

    @StateObject private var mapImages: MapboxStaticImages
    @StateObject private var maps: MapboxSettings

    init() {
        let options = LaunchOptions(arguments: CommandLine.arguments, bundle: .main)
        let modelWindows = StandaloneModelWindows(
            reader: StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory()))
        self.modelWindows = modelWindows
        _mobileReceiver = StateObject(wrappedValue: MobileReceiverModel(executable: options.cli))
        let commandLog = CLICommandLog()
        let cli = ProcessCLIClient(executable: options.cli, commandLog: commandLog)
        let projects = CLIProjectClient(cli: cli, traces: PackedTraceReader())
        let droneImport = DroneImportViewModel(
            service: DroneImportService(cli: cli, reader: DroneSourceReader(), grouping: DroneImportGrouping()))
        _droneImport = StateObject(wrappedValue: droneImport)
        let logger = ConsoleEchoLogger(subsystem: "dev.matthewr.echo")
        _mapImages = StateObject(wrappedValue: MapboxStaticImages(session: URLSession(configuration: .default)))
        let defaults = UserDefaults.standard
        _maps = StateObject(
            wrappedValue: MapboxSettings(defaults: defaults, environment: ProcessInfo.processInfo.environment))
        _terrainSources = StateObject(
            wrappedValue: TerrainSourceLibrary(store: UserDefaultsTerrainSourceStore(defaults: defaults)))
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
            fileDialogLocations: FileDialogLocations(defaults: .standard),
            previewControl: LivePreviewControl(files: .default, defaults: defaults),
            processingQueue: ProcessingQueue(
                client: projects,
                store: FileProcessingQueueStore(
                    root: FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
                        .appendingPathComponent("Echo/ProcessingQueue", isDirectory: true), files: .default),
                processInfo: .processInfo))
        _workspace = StateObject(wrappedValue: workspace)
        _artifacts = StateObject(wrappedValue: ArtifactViewModel(reader: reader))
        appDelegate.openModel = { [weak modelWindows] in modelWindows?.open($0) }
        appDelegate.openProject = { [weak workspace] in workspace?.openProject(at: $0) }
        appDelegate.launchModel = options.model
        #if ECHO_ANSIGHT
            let ansight = EchoAnsightIntegration(
                runtime: AnsightRuntime.shared,
                diagnostics: EchoViewerDiagnostics(application: .shared, workspace: workspace, defaults: defaults),
                screenCapture: EchoAnsightScreenCapture(runtime: AnsightRuntime.shared, application: .shared))
            appDelegate.startDiagnostics = { ansight.start() }
        #endif
        appDelegate.isImportingDrone = { [weak droneImport, weak wirelessDroneImport] in
            droneImport?.busy == true || wirelessDroneImport?.busy == true
        }
        appDelegate.termination = ApplicationTerminationCoordinator(
            work: workspace, confirmation: NativeQuitConfirmation())
    }

    var body: some Scene {
        Window("Projects", id: "echo") {
            WorkspaceView(
                workspace: workspace, artifacts: artifacts, droneImport: droneImport, terrainSources: terrainSources,
                showWirelessDroneImport: { showsWirelessDroneImport = true },
                showRuntimeInfo: { showsRuntimeInfo = true },
                canReceiveFromPhone: canReceiveFromPhone,
                showMobileReceiver: { workspace.showsMobileReceiver = true }
            )
            .disclosureGroupStyle(ClickableDisclosureStyle())
            .environmentObject(maps).environmentObject(mapImages)
            .onAppear { appDelegate.showProjects = { openWindow(id: "echo") } }
            .sheet(isPresented: $showsFlightComparison) {
                VStack {
                    HStack {
                        Text("Flight plan vs actual").font(.headline)
                        Spacer()
                        Button("Done") { showsFlightComparison = false }
                    }.padding()
                    FlightComparisonView().frame(minWidth: 950, minHeight: 650)
                }
            }
            .sheet(isPresented: $showsRuntimeInfo) { RuntimeInfoView(model: runtimeInfo) }
            .sheet(isPresented: $showsWirelessDroneImport, onDismiss: wirelessDroneImport.reset) {
                WirelessDroneImportView(model: wirelessDroneImport, imports: droneImport, workspace: workspace)
            }
            .sheet(
                isPresented: $workspace.showsMobileReceiver,
                onDismiss: {
                    Task { await workspace.reload() }
                }
            ) {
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
                Button("Flight plan vs actual…") { showsFlightComparison = true }
                Button("Open GLB…") { modelWindows.chooseFile() }.keyboardShortcut("o", modifiers: [.command, .shift])
            }
        }
        Settings {
            ApplicationSettingsView(workspace: workspace).environmentObject(maps).environmentObject(mapImages)
        }
    }

    private var canReceiveFromPhone: Bool {
        workspace.inspection != nil && workspace.canEdit && !mobileReceiver.running
    }
}
