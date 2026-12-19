import CoreLocation
import CoreMotion
import EchoDiagnostics
import EchoMaps
import EchoMobile
import EchoQuickTransfer
import MapboxMaps
import NetworkExtension
import SwiftUI
import UserNotifications

#if DEBUG
    import Ansight
#endif

@main
struct EchoMobileApplication: App {
    @Environment(\.scenePhase) private var scenePhase
    @StateObject private var notifications: ProcessingNotifications
    @StateObject private var model: CaptureViewModel

    @StateObject private var maps: MapboxSettings
    @StateObject private var offlineMaps: OfflineFieldMapModel

    init() {
        #if DEBUG
            setenv("ANSIGHT_ALLOW_REMOTE_TOOLS", "true", 1)
            do {
                try AnsightRuntime.shared.initializeAndActivateAnsightSdk(configureOptions: { options in
                    options.withToolGuard(.readOnly)
                    options.withCellularHostConnections()
                    options.withSessionJpegCapture(captureGpuBackedSurfaces: true)
                })
            } catch {
                print("Ansight initialization failed: \(error.localizedDescription)")
            }
        #endif
        let logger = ConsoleEchoLogger(subsystem: "com.alphaoutdoors.echo.mobile") { event, level, details in
            #if DEBUG
                try? AnsightRuntime.shared.event(
                    event, type: AnsightEventType(rawValue: level.rawValue) ?? .info, details: details)
            #endif
        }
        logger.info(
            "app.started",
            fields: [
                "version": Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String
                    ?? "unknown",
                "build": Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "unknown",
            ])
        let files = FileManager.default
        let documents = files.urls(for: .documentDirectory, in: .userDomainMask)[0]
        let library = FileCaptureLibrary(root: documents.appendingPathComponent("Captures"), files: files)
        let reviewLibrary = FileReviewLibrary(root: documents.appendingPathComponent("DesktopReviews"), files: files)
        let defaults = UserDefaults.standard
        _maps = StateObject(
            wrappedValue: MapboxSettings(defaults: defaults, environment: ProcessInfo.processInfo.environment))
        _offlineMaps = StateObject(
            wrappedValue: OfflineFieldMapModel(
                makeManager: { token in
                    MapboxOptions.accessToken = token
                    MapboxMapsOptions.tileStore = .default
                    return OfflineManager()
                }, tileStore: .default))
        let droneIdentity = defaults.string(forKey: "echo.dji.installIdentity") ?? UUID().uuidString.lowercased()
        defaults.set(droneIdentity, forKey: "echo.dji.installIdentity")
        #if DEBUG
            // Local capture-replay diagnostics. Never persist or ship captured client identities.
            let mediaIdentity = ProcessInfo.processInfo.environment["ECHO_DJI_MEDIA_IDENTITY"] ?? droneIdentity
            let routingID = ProcessInfo.processInfo.environment["ECHO_DJI_ROUTING_ID"].flatMap(UInt32.init)
        #else
            let mediaIdentity = droneIdentity
            let routingID: UInt32? = nil
        #endif
        let droneImport = DroneImportModel(
            bluetooth: DJIBluetoothConnection(identity: droneIdentity, logger: logger, mediaIdentity: mediaIdentity),
            wifi: QuickTransferWiFiConnection(network: DroneWiFiNetwork(manager: .shared), logger: logger),
            session: DJIPhotoSession(
                transport: DJIUDPConnection(logger: logger), identity: mediaIdentity, logger: logger,
                localRoutingID: routingID),
            downloader: DJIPhotoDownloader(), library: library, logger: logger)
        let activity = ForegroundActivity(application: .shared)
        let reviews = HTTPSDesktopReviewClient(logger: logger)
        _notifications = StateObject(wrappedValue: ProcessingNotifications(center: .current(), client: reviews))
        _model = StateObject(
            wrappedValue: CaptureViewModel(
                activity: activity, videoExtractor: VideoFrameExtractor(),
                locationIndex: PhotoLocationIndex(directory: URL.cachesDirectory) { PhotoLocation.read($0) },
                library: library,
                scans: ScanLibrary(root: documents.appendingPathComponent("LiDARScans"), files: files),
                transfer: HTTPSDesktopTransferClient(logger: logger),
                reviews: reviews,
                reviewLibrary: reviewLibrary,
                engine: NativeAlignmentEngine(
                    activity: activity,
                    preparer: NativePhotoPreparer(), library: reviewLibrary, captures: library,
                    jobs: FileProcessingJobStore(captures: library, files: files), logger: logger),
                location: CaptureLocationService(
                    manager: CLLocationManager(), motion: CMMotionManager(), logger: logger),
                droneImport: droneImport, photoSampler: NativePhotoSubsetSampler(),
                storage: CaptureStorageService(captures: library, reviews: reviewLibrary, files: files), logger: logger,
                pairings: KeychainDesktopPairingStore())
        )
    }

    var body: some Scene {
        WindowGroup {
            CaptureLibraryView(model: model)
                .environmentObject(notifications)
                .environmentObject(maps)
                .environmentObject(offlineMaps)
                .onChange(of: scenePhase) { _, phase in
                    model.logger.info("app.lifecycle", fields: ["phase": String(describing: phase)])
                }
                .onReceive(NotificationCenter.default.publisher(for: UIApplication.didReceiveMemoryWarningNotification))
            { _ in
                model.logger.record("app.memoryWarning", level: .warning, fields: [:])
            }
        }
    }
}
