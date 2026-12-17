import Combine
import EchoDiagnostics
import EchoDrone
import EchoQuickTransfer
import Foundation

@MainActor
final class WirelessDroneImportModel: ObservableObject {
    private let bluetooth: any QuickTransferBluetooth
    private let wifi: any QuickTransferWiFiConnecting
    private let session: any QuickTransferPhotoSession
    private let downloader: any QuickTransferDownloading
    private let downloads: WirelessDroneDownloadStore
    private let logger: any EchoLogging
    let monitor = DroneImportMonitor()
    @Published private(set) var downloading = false
    private var operation: Task<Void, Never>?
    private var directory: URL?
    private var downloaded: Set<UInt32> = []
    @Published private(set) var devices: [QuickTransferDevice] = []
    @Published private(set) var photos: [QuickTransferPhoto] = []
    @Published private(set) var busy = false
    @Published private(set) var connected = false
    @Published private(set) var hasMore = false
    @Published private(set) var source: DroneSource?
    @Published private(set) var status = "Land and power on your Mini 3 Pro, then scan nearby."
    @Published private(set) var error: String?
    @Published var selection: Set<UInt32> = []

    init(
        bluetooth: any QuickTransferBluetooth, wifi: any QuickTransferWiFiConnecting,
        session: any QuickTransferPhotoSession, downloader: any QuickTransferDownloading,
        downloads: WirelessDroneDownloadStore, logger: any EchoLogging
    ) {
        self.bluetooth = bluetooth
        self.wifi = wifi
        self.session = session
        self.downloader = downloader
        self.downloads = downloads
        self.logger = logger
    }

    var canReviewDownloads: Bool { !downloaded.isEmpty && !busy }

    func scan() {
        run("scan") {
            self.disconnect()
            self.status = "Looking for nearby DJI devices…"
            self.devices = []
            self.devices = try await self.bluetooth.scan()
            self.status =
                self.devices.isEmpty
                ? "No drone found. Keep it powered on nearby and close DJI Fly, then scan again."
                : "Select your Mini 3 Pro to connect."
        }
    }

    func connect(_ device: QuickTransferDevice) {
        run("connect") {
            self.disconnect()
            self.photos = []
            self.selection = []
            // A new drone/session can reuse media IDs, so its downloads must start separately.
            try self.removeDownloads()
            let credentials = try await self.bluetooth.connect(device) { self.status = $0 }
            self.status = "Joining the drone's Wi-Fi. Allow Bluetooth, Location and Local Network access if prompted…"
            try await self.wifi.join(credentials)
            self.bluetooth.close()
            self.status = "Opening the drone's photo album…"
            try await self.session.open()
            self.connected = true
            try await self.loadPage()
        }
    }

    func more() { run("catalogue") { try await self.loadPage() } }

    func downloadSelected() {
        let chosen = photos.filter { selection.contains($0.id) }
        guard !chosen.isEmpty else { return }
        run("download", fields: ["photos": String(chosen.count)]) {
            self.monitor.update("Preparing download…")
            self.downloading = true
            defer { self.downloading = false }
            if self.directory == nil { self.directory = try self.downloads.create() }
            guard let directory = self.directory else { return }
            for (index, photo) in chosen.enumerated() {
                try Task.checkCancellation()
                if self.downloaded.contains(photo.id) { continue }
                try self.session.checkConnection()
                self.monitor.update(
                    "Downloading from DJI…", detail: "\(index + 1) of \(chosen.count) · \(photo.name)",
                    fraction: Double(index) / Double(chosen.count))
                let data = try await self.downloader.original(photo)
                try Task.checkCancellation()
                let downloads = self.downloads
                try await Task.detached(priority: .userInitiated) {
                    try downloads.save(data, photo: photo, in: directory)
                }.value
                self.downloaded.insert(photo.id)
                self.logger.info(
                    "drone.mac.photo.saved", fields: ["photoId": String(photo.id), "bytes": String(data.count)])
            }
            try Task.checkCancellation()
            try self.prepareReview()
        }
    }

    func reviewDownloads() {
        guard canReviewDownloads else { return }
        do { try prepareReview() } catch {
            logger.failure("drone.mac.review", error: error)
            self.error = error.localizedDescription
        }
    }

    func cancel() { operation?.cancel() }

    func reset() {
        guard !busy else { return }
        disconnect()
        do { try removeDownloads() } catch { logger.failure("drone.mac.cleanup", error: error) }
        devices = []
        photos = []
        selection = []
        source = nil
        error = nil
        status = "Land and power on your Mini 3 Pro, then scan nearby."
    }

    private func loadPage() async throws {
        status = "Loading photos…"
        photos += try await session.nextPage()
        hasMore = session.hasMore
        status = "\(photos.count) photos found. Select photos to download and review."
    }

    private func prepareReview() throws {
        guard let directory, !downloaded.isEmpty else { return }
        source = try downloads.source(in: directory)
        disconnect()
        status = "Downloaded \(downloaded.count) photos. Review them before creating projects."
    }

    private func removeDownloads() throws {
        if let directory { try downloads.remove(directory) }
        directory = nil
        downloaded = []
        source = nil
    }

    private func disconnect() {
        bluetooth.close()
        session.close()
        wifi.leave()
        connected = false
        hasMore = false
    }

    private func run(_ name: String, fields: [String: String] = [:], work: @escaping @MainActor () async throws -> Void)
    {
        guard !busy else { return }
        busy = true
        error = nil
        let trace = EchoLogOperation("drone.mac." + name, logger: logger, fields: fields)
        operation = Task {
            defer {
                busy = false
                operation = nil
            }
            do {
                try await work()
                trace.complete()
            } catch is CancellationError {
                trace.fail(CancellationError())
                disconnect()
                status = "Stopped. You can review photos already downloaded."
            } catch {
                trace.fail(error)
                disconnect()
                self.error = error.localizedDescription
                status = "The transfer could not finish. You can review photos already downloaded."
            }
        }
    }
}
