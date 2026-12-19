import EchoMobile
import Foundation

actor ScanLibrary {
    private let root: URL
    private let archive: ScanArchive
    private let files: FileManager

    init(root: URL, files: FileManager) {
        self.root = root
        self.files = files
        archive = ScanArchive(files: files)
    }

    func list() throws -> [URL] {
        try files.createDirectory(at: root, withIntermediateDirectories: true)
        return try files.contentsOfDirectory(at: root, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)
            .filter { $0.pathExtension == "echoscan" }.sorted { $0.lastPathComponent > $1.lastPathComponent }
    }

    func save(_ scan: LiDARScan) throws {
        let id = UUID().uuidString
        let date = Date.now.ISO8601Format().replacingOccurrences(of: ":", with: "-")
        let target = root.appendingPathComponent("Scan-\(date)-\(id.prefix(6)).echoscan")
        let temporary = root.appendingPathComponent("." + id)
        defer { try? files.removeItem(at: temporary) }
        try archive.save(scan, to: temporary)
        try files.moveItem(at: temporary, to: target)
    }

    func remove(_ url: URL) throws {
        guard try list().contains(url) else { throw MobileError("Unknown scan.") }
        try files.removeItem(at: url)
    }

    func export(_ url: URL) throws -> URL {
        guard try list().contains(url) else { throw MobileError("Unknown scan.") }
        let scan = try archive.load(url)
        let output = files.temporaryDirectory.appendingPathComponent(
            url.deletingPathExtension().lastPathComponent + ".glb")
        try scan.model().write(to: output, options: .atomic)
        return output
    }
}
