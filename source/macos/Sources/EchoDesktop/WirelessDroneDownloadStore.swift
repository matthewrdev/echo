import EchoDrone
import EchoQuickTransfer
import Foundation

struct WirelessDroneDownloadStore {
    private let files: FileManager
    private let root: URL
    private let reader: DroneSourceReader

    init(files: FileManager, root: URL, reader: DroneSourceReader) {
        self.files = files
        self.root = root
        self.reader = reader
    }

    func create() throws -> URL {
        let directory = root.appendingPathComponent("echo-wireless-drone-" + UUID().uuidString, isDirectory: true)
        try files.createDirectory(at: directory.appendingPathComponent("DCIM"), withIntermediateDirectories: true)
        return directory
    }

    func save(_ data: Data, photo: QuickTransferPhoto, in directory: URL) throws {
        // Full media IDs distinguish internal storage from SD-card files with the same displayed name.
        let url = directory.appendingPathComponent("DCIM/\(photo.id).jpg")
        try data.write(to: url, options: .atomic)
        if let date = photo.capturedAt { try files.setAttributes([.modificationDate: date], ofItemAtPath: url.path) }
    }

    func source(in directory: URL) throws -> DroneSource { try reader.downloadedSource(at: directory) }
    func remove(_ directory: URL) throws { try files.removeItem(at: directory) }
}
