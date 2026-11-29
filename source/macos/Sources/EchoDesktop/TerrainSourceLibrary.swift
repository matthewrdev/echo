import SwiftUI

@MainActor
final class TerrainSourceLibrary: ObservableObject {
    private let store: TerrainSourceStore
    @Published private(set) var custom: [TerrainSource]

    init(store: TerrainSourceStore) {
        self.store = store
        custom = store.load()
    }

    var sources: [TerrainSource] { TerrainSourceCatalog.sources + custom }

    func save(_ source: TerrainSource) throws {
        let updated = custom.filter { $0.id != source.id } + [source]
        try store.save(updated)
        custom = updated
    }

    func remove(_ source: TerrainSource) throws {
        let updated = custom.filter { $0.id != source.id }
        try store.save(updated)
        custom = updated
    }
}
