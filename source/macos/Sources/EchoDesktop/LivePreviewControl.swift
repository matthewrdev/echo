import Foundation

// A project-local control shared with the running processor. It is not part of
// reconstruction settings, checkpoints, or artifact fingerprints.
final class LivePreviewControl {
    private let files: FileManager

    init(files: FileManager) { self.files = files }

    func mode(root: String) -> ProcessingOutputMode {
        let path = URL(fileURLWithPath: root).appendingPathComponent("work/output-mode")
        if let value = try? String(contentsOf: path, encoding: .utf8),
            let mode = ProcessingOutputMode(rawValue: value.trimmingCharacters(in: .whitespacesAndNewlines))
        {
            return mode
        }
        return files.fileExists(atPath: marker(root: root).path) ? .stages : .full
    }

    func isEnabled(root: String) -> Bool { mode(root: root) == .full }

    func setEnabled(_ enabled: Bool, root: String) throws {
        try setMode(enabled ? .full : .stages, root: root)
    }

    func setMode(_ mode: ProcessingOutputMode, root: String) throws {
        guard !root.isEmpty else { return }
        let path = marker(root: root)
        try files.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
        // Maintain compatibility with older processors that only read the pause marker.
        if mode == .full {
            if files.fileExists(atPath: path.path) { try files.removeItem(at: path) }
        } else {
            try Data().write(to: path, options: .atomic)
        }
        try Data(mode.rawValue.utf8).write(
            to: path.deletingLastPathComponent().appendingPathComponent("output-mode"), options: .atomic)
    }

    private func marker(root: String) -> URL {
        URL(fileURLWithPath: root).appendingPathComponent("work/live-previews.paused")
    }
}
