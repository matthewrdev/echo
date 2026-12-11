import EchoDiagnostics
import EchoMobile
import EchoQuickTransfer
import Foundation
import SwiftUI

@MainActor
final class DroneImportModel: ObservableObject {
    private let logger: any EchoLogging
    private let bluetooth: QuickTransferBluetooth
    private let wifi: QuickTransferWiFiConnecting
    private let session: QuickTransferPhotoSession
    private let downloader: QuickTransferDownloading
    private let library: CaptureLibrary
    private var operation: Task<Void, Never>?
    private var connectionGeneration = UUID()
    private var thumbnailDownloads = 0
    @Published var devices: [QuickTransferDevice] = []
    @Published var photos: [QuickTransferPhoto] = []
    @Published var selected: Set<UInt32> = []
    @Published var thumbnails: [UInt32: Data] = [:]
    @Published var status = "Power on your drone nearby."
    @Published var error: String?
    @Published var busy = false
    @Published var connected = false
    @Published var hasMore = false
    @Published var imported = 0
    @Published var filter = QuickTransferPhotoFilter() {
        didSet {
            if filter != oldValue { selected = [] }
        }
    }
    @Published private(set) var locations: [UInt32: QuickTransferPhotoLocation] = [:]
    @Published private(set) var locationChecks: Set<UInt32> = []
    @Published private(set) var locationFailures: Set<UInt32> = []

    var visiblePhotos: [QuickTransferPhoto] {
        photos.filter { filter.includes($0, location: locations[$0.id]) }
    }

    var selectedBytes: Int64 {
        photos.filter { selected.contains($0.id) }.reduce(0) { $0 + Int64($1.byteCount) }
    }

    func toggle(_ photo: QuickTransferPhoto) {
        guard !busy, photo.byteCount > 0, photo.byteCount <= 40 * 1024 * 1024 else { return }
        if !selected.insert(photo.id).inserted { selected.remove(photo.id) }
    }

    func selectAll() {
        run("selectAll") {
            try await self.loadAllPages()
            if self.filter.center != nil { try await self.readLocations() }
            self.selected = Set(
                self.visiblePhotos.filter { $0.byteCount > 0 && $0.byteCount <= 40 * 1024 * 1024 }.map(\.id))
            self.status = "Selected \(self.selected.count) matching photos."
        }
    }

    func prepareLocations() {
        run("locations") {
            try await self.loadAllPages()
            try await self.readLocations()
            self.status = "Locations available for \(self.locations.count) of \(self.photos.count) photos."
        }
    }

    func applyFilter(_ value: QuickTransferPhotoFilter) {
        filter = value
        guard value.isActive else { return }
        run("filter") {
            try await self.loadAllPages()
            if value.center != nil { try await self.readLocations() }
            self.status = "\(self.visiblePhotos.count) photos match the filters."
        }
    }

    private func loadAllPages() async throws {
        while hasMore {
            try Task.checkCancellation()
            try await loadPage()
        }
    }

    private func readLocations() async throws {
        for photo in photos where !locationChecks.contains(photo.id) {
            try Task.checkCancellation()
            try session.checkConnection()
            status = "Reading photo locations: \(locationChecks.count + 1) of \(photos.count)…"
            do {
                if let location = try await downloader.location(photo) { locations[photo.id] = location }
                locationChecks.insert(photo.id)
                locationFailures.remove(photo.id)
            } catch is CancellationError {
                throw CancellationError()
            } catch {
                locationFailures.insert(photo.id)
                logger.failure("drone.location", error: error, fields: ["photoId": String(photo.id)])
            }
        }
    }

    init(
        bluetooth: QuickTransferBluetooth, wifi: QuickTransferWiFiConnecting, session: QuickTransferPhotoSession,
        downloader: QuickTransferDownloading, library: CaptureLibrary, logger: any EchoLogging
    ) {
        self.logger = logger
        self.bluetooth = bluetooth
        self.wifi = wifi
        self.session = session
        self.downloader = downloader
        self.library = library
    }

    func scan() {
        run("scan") {
            self.disconnect()
            self.devices = []
            self.status = "Looking for nearby DJI devices…"
            self.devices = try await self.bluetooth.scan()
            self.status =
                self.devices.isEmpty
                ? "No drone found. Keep it powered on nearby and close DJI Fly, then scan again."
                : "Choose your drone below."
        }
    }

    func connect(_ device: QuickTransferDevice) {
        run("connect") {
            do {
                let credentials = try await self.bluetooth.connect(device) { self.status = $0 }
                self.status = "Joining the drone's Wi-Fi. Accept the iOS connection prompt…"
                try await self.wifi.join(credentials)
                self.bluetooth.close()
                self.status = "Opening the drone's photo album…"
                try await self.session.open()
                self.connected = true
                try await self.loadPage()
            } catch {
                self.disconnect()
                throw error
            }
        }
    }

    func more() { run("catalogue") { try await self.loadPage() } }

    func loadThumbnail(_ photo: QuickTransferPhoto) async {
        let generation = connectionGeneration
        guard thumbnails[photo.id] == nil else { return }
        do {
            while thumbnailDownloads >= 3 {
                try Task.checkCancellation()
                guard generation == connectionGeneration else { return }
                try await Task.sleep(for: .milliseconds(100))
            }
            try Task.checkCancellation()
            guard generation == connectionGeneration, connected else { return }
            thumbnailDownloads += 1
            defer { thumbnailDownloads -= 1 }
            try session.checkConnection()
            let thumbnail = try await downloader.thumbnail(photo)
            if generation == connectionGeneration { thumbnails[photo.id] = thumbnail }
        } catch {
            logger.failure("drone.thumbnail", error: error, fields: ["photoId": String(photo.id)])
            // Some firmware has no embedded preview. The original remains available to import.
        }
    }

    func importSelected(to project: CaptureProject) {
        let chosen = photos.filter { selected.contains($0.id) }
        run("import", fields: ["photos": String(chosen.count)]) {
            var saved: [URL] = []
            for (index, photo) in chosen.enumerated() {
                try Task.checkCancellation()
                try self.session.checkConnection()
                self.status = "Importing \(index + 1) of \(chosen.count): \(photo.name)…"
                let data = try await self.downloader.original(photo)
                try Task.checkCancellation()
                saved.append(try self.library.add(data, extension: "jpg", to: project))
                self.selected.remove(photo.id)
                self.imported += 1
            }
            if !saved.isEmpty && saved.count <= LocalProcessingLimits.maximumPhotos {
                try self.library.savePreviewSelection(saved, in: project)
            }
            self.status = "Imported \(saved.count) photos. Close this album and choose Process on iPhone for a preview."
        }
    }

    func cancel() {
        operation?.cancel()
        // The operation performs cleanup before releasing busy, so a retry cannot race stale callbacks.
    }

    func dismiss() {
        operation?.cancel()
        disconnect()
    }

    private func loadPage() async throws {
        status = "Loading photos…"
        let page = try await session.nextPage()
        let known = Set(photos.map(\.id))
        photos += page.filter { !known.contains($0.id) }
        hasMore = session.hasMore
        status = "\(photos.count) photos found. Select an overlapping group to preview."
    }

    private func run(
        _ name: String, fields: [String: String] = [:], work: @escaping @MainActor () async throws -> Void
    ) {
        guard !busy else { return }
        busy = true
        error = nil
        let trace = EchoLogOperation("drone." + name, logger: logger, fields: fields)
        operation = Task {
            defer {
                self.busy = false
                self.operation = nil
            }
            do {
                try await work()
                trace.complete()
            } catch is CancellationError {
                trace.fail(CancellationError())
                self.disconnect()
                self.status = "Stopped. Photos already imported remain in this capture."
            } catch {
                trace.fail(error)
                self.error = error.localizedDescription
                self.status = "The transfer could not finish. Photos already imported remain in this capture."
                self.disconnect()
            }
        }
    }

    private func disconnect() {
        connectionGeneration = UUID()
        bluetooth.close()
        session.close()
        wifi.leave()
        connected = false
        hasMore = false
        photos = []
        thumbnails = [:]
        selected = []
        locations = [:]
        locationChecks = []
        locationFailures = []
        filter = QuickTransferPhotoFilter()
    }
}
