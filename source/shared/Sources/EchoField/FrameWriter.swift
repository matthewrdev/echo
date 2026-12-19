import CryptoKit
import Foundation

actor FrameWriter {
    private let directory: URL
    private(set) var paths: [String] = []

    init(directory: URL) {
        self.directory = directory
    }

    func save(_ data: Data) throws {
        let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        let name = String(format: "frame-%04d-", paths.count + 1) + digest + ".jpg"
        let url = directory.appendingPathComponent(name)
        do {
            try data.write(to: url, options: .withoutOverwriting)
        } catch CocoaError.fileWriteFileExists {
            guard try Data(contentsOf: url) == data else { throw CocoaError(.fileWriteFileExists) }
        }
        paths.append(url.path)
    }
}
