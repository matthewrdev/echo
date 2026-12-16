import EchoMaps
import MapboxMaps
import SwiftUI

@MainActor
final class OfflineFieldMapModel: ObservableObject {
    @Published var ready = false
    @Published var working = false
    @Published var message = ""
    @Published var stored = false
    private let makeManager: (String) -> OfflineManager
    private let tileStore: TileStore
    private var currentToken = ""
    private var manager: OfflineManager?
    private var operation: Cancelable?
    private var generation = UUID()

    init(makeManager: @escaping (String) -> OfflineManager, tileStore: TileStore) {
        self.makeManager = makeManager
        self.tileStore = tileStore
    }

    func prepare(token: String) {
        guard token.hasPrefix("pk.") else {
            ready = false
            return
        }
        if manager == nil || token != currentToken {
            manager = makeManager(token)
            currentToken = token
        }
        ready = true
    }

    func configure(token: String, regionID: String) {
        prepare(token: token)
        guard ready, !working else { return }
        generation = UUID()
        stored = false
        message = ""
        refresh(regionID: regionID)
    }

    func refresh(regionID: String) {
        let current = generation
        tileStore.allTileRegions { [weak self] result in
            Task { @MainActor in
                guard self?.generation == current else { return }
                switch result {
                case .success(let regions):
                    self?.stored = regions.contains {
                        $0.id == regionID && $0.completedResourceCount == $0.requiredResourceCount
                            && $0.requiredResourceCount > 0
                    }
                    if self?.stored == true {
                        self?.message = "Downloaded region available. Saved photos and results also work offline."
                    }
                case .failure(let error): self?.message = error.localizedDescription
                }
            }
        }
    }

    func download(scene: MapScene, regionID: String) {
        guard let manager, !working else { return }
        let coordinates = scene.markers.map(\.coordinate) + scene.shapes.flatMap(\.coordinates)
        guard let first = coordinates.first else {
            message = "No capture region to download."
            return
        }
        let south = max(-85, (coordinates.map(\.latitude).min() ?? first.latitude) - 0.002)
        let north = min(85, (coordinates.map(\.latitude).max() ?? first.latitude) + 0.002)
        let west = max(-180, (coordinates.map(\.longitude).min() ?? first.longitude) - 0.002)
        let east = min(180, (coordinates.map(\.longitude).max() ?? first.longitude) + 0.002)
        guard north - south < 0.1, east - west < 0.1 else {
            message = "Choose a capture spanning less than 0.1° in each direction for an offline region."
            return
        }
        working = true
        stored = false
        let style = StyleURI(rawValue: "mapbox://styles/mapbox/" + scene.style) ?? .outdoors
        message = "Downloading map style…"
        let current = UUID()
        generation = current
        let geometry = Geometry.polygon(
            Polygon([
                [
                    CLLocationCoordinate2D(latitude: south, longitude: west),
                    CLLocationCoordinate2D(latitude: south, longitude: east),
                    CLLocationCoordinate2D(latitude: north, longitude: east),
                    CLLocationCoordinate2D(latitude: north, longitude: west),
                    CLLocationCoordinate2D(latitude: south, longitude: west),
                ]
            ]))
        guard
            let styleOptions = StylePackLoadOptions(
                glyphsRasterizationMode: .ideographsRasterizedLocally, metadata: nil, acceptExpired: false)
        else {
            finish("Could not prepare offline style.")
            return
        }
        operation = manager.loadStylePack(
            for: style,
            loadOptions: styleOptions
        ) { _ in
        } completion: { [weak self] result in
            Task { @MainActor in
                guard let self, self.generation == current else { return }
                switch result {
                case .failure(let error): self.finish(error.localizedDescription)
                case .success:
                    let descriptor = manager.createTilesetDescriptor(
                        for: TilesetDescriptorOptions(styleURI: style, zoomRange: 10...17, tilesets: nil))
                    guard
                        let options = TileRegionLoadOptions(
                            geometry: geometry, descriptors: [descriptor], metadata: ["name": regionID],
                            acceptExpired: false)
                    else {
                        self.finish("Could not define offline region.")
                        return
                    }
                    self.operation = self.tileStore.loadTileRegion(forId: regionID, loadOptions: options) {
                        [weak self] progress in
                        Task { @MainActor in
                            guard self?.generation == current else { return }
                            self?.message =
                                "Downloading: \(progress.completedResourceCount) / \(progress.requiredResourceCount) resources"
                        }
                    } completion: { [weak self] result in
                        Task { @MainActor in
                            guard let self, self.generation == current else { return }
                            switch result {
                            case .success:
                                self.finish("Region downloaded for offline use.")
                                self.stored = true
                            case .failure(let error): self.finish(error.localizedDescription)
                            }
                        }
                    }
                }
            }
        }
    }

    func cancel() {
        generation = UUID()
        operation?.cancel()
        finish("Download paused. Download again to resume missing resources.")
    }

    func remove(regionID: String) {
        guard !working else { return }
        generation = UUID()
        tileStore.removeTileRegion(forId: regionID)
        stored = false
        message = "Offline region removed. Shared cached resources may remain."
    }

    private func finish(_ message: String) {
        self.message = message
        working = false
        operation = nil
    }
}
