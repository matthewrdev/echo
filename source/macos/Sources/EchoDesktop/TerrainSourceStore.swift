import Foundation

protocol TerrainSourceStore {
    func load() -> [TerrainSource]
    func save(_ sources: [TerrainSource]) throws
}
