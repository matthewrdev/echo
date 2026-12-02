import Foundation

// A project-local control shared with the running processor. It is not part of
// reconstruction settings, checkpoints, or artifact fingerprints.
final class LivePreviewControl {
    private let files: FileManager

    init(files: FileManager) { self.files = files }

    func isEnabled(root: String) -> Bool {
        !files.fileExists(atPath: marker(root: root).path)
    }

    func setEnabled(_ enabled: Bool, root: String) throws {
        guard !root.isEmpty else { return }
        let path = marker(root: root)
        if enabled {
            if files.fileExists(atPath: path.path) { try files.removeItem(at: path) }
        } else {
            try files.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Data().write(to: path, options: .atomic)
        }
    }

    private func marker(root: String) -> URL {
        URL(fileURLWithPath: root).appendingPathComponent("work/live-previews.paused")
    }
}
