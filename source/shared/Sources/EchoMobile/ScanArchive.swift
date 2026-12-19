import Foundation

public struct ScanArchive {
    private let files: FileManager

    public init(files: FileManager) { self.files = files }

    public func load(_ url: URL) throws -> LiDARScan {
        let values = try url.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey])
        guard values.isRegularFile == true, (values.fileSize ?? 0) <= 128 * 1024 * 1024 else {
            throw MobileError("Expected an Echo scan up to 128 MB.")
        }
        let scan = try PropertyListDecoder().decode(LiDARScan.self, from: Data(contentsOf: url, options: .mappedIfSafe))
        try scan.validate()
        return scan
    }

    public func save(_ scan: LiDARScan, to url: URL) throws {
        try scan.validate()
        let encoder = PropertyListEncoder()
        encoder.outputFormat = .binary
        let data = try encoder.encode(scan)
        guard data.count <= 128 * 1024 * 1024 else { throw MobileError("Scan exceeds the 128 MB limit.") }
        try data.write(to: url, options: [.withoutOverwriting, .completeFileProtectionUnlessOpen])
    }

    public func export(_ scan: LiDARScan, into directory: URL) throws {
        let temporary = directory.deletingLastPathComponent().appendingPathComponent(".echo-" + UUID().uuidString)
        try files.createDirectory(at: temporary, withIntermediateDirectories: false)
        defer { try? files.removeItem(at: temporary) }
        try scan.model().write(to: temporary.appendingPathComponent("model.glb"))
        var cameras: [[String: Any]] = []
        for (index, photo) in scan.photos.enumerated() {
            let name = String(format: "image-%03d.jpg", index + 1)
            try photo.jpeg.write(to: temporary.appendingPathComponent(name))
            cameras.append(["name": name, "cameraToWorld": photo.cameraToWorld, "intrinsics": photo.intrinsics])
        }
        let metadata: [String: Any] = [
            "units": "metres", "world": "ARKit local, Y up", "camera": "X right, Y up, viewing along -Z",
            "matrixOrder": "column-major", "intrinsics": "pixels, native sensor image, top-left origin",
            "photos": cameras,
        ]
        try JSONSerialization.data(withJSONObject: metadata, options: [.sortedKeys, .prettyPrinted])
            .write(to: temporary.appendingPathComponent("cameras.json"))
        try files.moveItem(at: temporary, to: directory)
    }
}
