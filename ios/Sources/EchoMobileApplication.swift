import CoreLocation
import CoreMotion
import EchoMobile
import EchoQuickTransfer
import NetworkExtension
import SwiftUI

#if DEBUG
    import Ansight
#endif

@main
struct EchoMobileApplication: App {
    @StateObject private var model: CaptureViewModel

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
        let files = FileManager.default
        let documents = files.urls(for: .documentDirectory, in: .userDomainMask)[0]
        let library = FileCaptureLibrary(root: documents.appendingPathComponent("Captures"), files: files)
        let reviewLibrary = FileReviewLibrary(root: documents.appendingPathComponent("DesktopReviews"), files: files)
        let defaults = UserDefaults.standard
        let droneIdentity = defaults.string(forKey: "echo.dji.installIdentity") ?? UUID().uuidString.lowercased()
        defaults.set(droneIdentity, forKey: "echo.dji.installIdentity")
        let droneImport = DroneImportModel(
            bluetooth: DJIBluetoothConnection(identity: droneIdentity),
            wifi: DroneWiFiConnection(manager: .shared),
            session: DJIPhotoSession(transport: DJIUDPConnection(), identity: droneIdentity),
            downloader: DJIPhotoDownloader(), library: library)
        _model = StateObject(
            wrappedValue: CaptureViewModel(
                library: library, transfer: HTTPSDesktopTransferClient(), reviews: HTTPSDesktopReviewClient(),
                reviewLibrary: reviewLibrary,
                engine: NativeAlignmentEngine(
                    preparer: NativePhotoPreparer(), library: reviewLibrary, captures: library),
                location: CaptureLocationService(manager: CLLocationManager(), motion: CMMotionManager()),
                droneImport: droneImport,
                storage: CaptureStorageService(captures: library, reviews: reviewLibrary, files: files)))
    }

    var body: some Scene {
        WindowGroup { CaptureLibraryView(model: model) }
    }
}
