import Foundation

public struct CaptureTerrainStore {
    private let file: URL

    public init(directory: URL) {
        file = directory.appendingPathComponent("offline-dem.plist")
    }

    public func save(_ terrain: CaptureTerrain) throws {
        try terrain.validate()
        try PropertyListEncoder().encode(terrain).write(to: file, options: .atomic)
    }

    public func load() throws -> CaptureTerrain? {
        guard FileManager.default.fileExists(atPath: file.path) else { return nil }
        let terrain = try PropertyListDecoder().decode(CaptureTerrain.self, from: Data(contentsOf: file))
        try terrain.validate()
        return terrain
    }

    public func remove() throws { try FileManager.default.removeItem(at: file) }
}
