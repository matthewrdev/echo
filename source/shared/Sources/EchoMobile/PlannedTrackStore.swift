import Foundation

public struct PlannedTrackStore: Sendable {
    private let file: URL

    public init(directory: URL) {
        file = directory.appendingPathComponent("planned-track.json")
    }

    public func load() throws -> PlannedTrack? {
        guard FileManager.default.fileExists(atPath: file.path) else { return nil }
        let values = try file.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey])
        guard values.isRegularFile == true, values.isSymbolicLink != true, (values.fileSize ?? 0) <= 4 * 1024 * 1024
        else { throw MobileError("Invalid saved track or file larger than 4 MB.") }
        return try JSONDecoder().decode(PlannedTrack.self, from: Data(contentsOf: file))
    }

    public func save(_ track: PlannedTrack?) throws {
        if let track {
            try JSONEncoder().encode(track).write(to: file, options: .atomic)
        } else if FileManager.default.fileExists(atPath: file.path) {
            try FileManager.default.removeItem(at: file)
        }
    }

    public func importTrack(from url: URL) throws -> PlannedTrack {
        let document = try FlightDocumentReader().read(url: url)
        let paths = document.geometries.filter { $0.kind == "line" && $0.coordinates.count >= 2 }
        let track = try PlannedTrack(name: url.lastPathComponent, segments: paths.map(\.coordinates))
        try save(track)
        return track
    }
}
