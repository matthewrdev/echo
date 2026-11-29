import Foundation

final class UserDefaultsTerrainSourceStore: TerrainSourceStore {
    private let defaults: UserDefaults

    init(defaults: UserDefaults) { self.defaults = defaults }

    func load() -> [TerrainSource] {
        guard let data = defaults.data(forKey: "echo.terrain.customSources") else { return [] }
        return (try? JSONDecoder().decode([TerrainSource].self, from: data)) ?? []
    }

    func save(_ sources: [TerrainSource]) throws {
        defaults.set(try JSONEncoder().encode(sources), forKey: "echo.terrain.customSources")
    }
}
