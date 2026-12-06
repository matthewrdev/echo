import Foundation

// Publishes the global default or project override to the running processor.
// This is separate from reconstruction settings, checkpoints, and fingerprints.
final class LivePreviewControl {
    private let files: FileManager
    private let defaults: UserDefaults

    init(files: FileManager, defaults: UserDefaults = .standard) {
        self.files = files
        self.defaults = defaults
    }

    var defaultMode: ProcessingOutputMode {
        get {
            ProcessingOutputMode(rawValue: defaults.string(forKey: "echo.processing.outputMode") ?? "") ?? .full
        }
        set { defaults.set(newValue.rawValue, forKey: "echo.processing.outputMode") }
    }

    func mode(root: String) -> ProcessingOutputMode {
        overrideMode(root: root) ?? defaultMode
    }

    func overrideMode(root: String) -> ProcessingOutputMode? {
        guard !root.isEmpty, !files.fileExists(atPath: inheritanceMarker(root: root).path) else { return nil }
        let path = URL(fileURLWithPath: root).appendingPathComponent("work/output-mode")
        if let value = try? String(contentsOf: path, encoding: .utf8),
            let mode = ProcessingOutputMode(rawValue: value.trimmingCharacters(in: .whitespacesAndNewlines))
        {
            return mode
        }
        return files.fileExists(atPath: marker(root: root).path) ? .stages : nil
    }

    func isEnabled(root: String) -> Bool { mode(root: root) == .full }

    func setEnabled(_ enabled: Bool, root: String) throws {
        try setMode(enabled ? .full : .stages, root: root)
    }

    func setMode(_ mode: ProcessingOutputMode, root: String) throws {
        try setOverride(mode, root: root)
    }

    func setOverride(_ mode: ProcessingOutputMode?, root: String) throws {
        guard !root.isEmpty else { return }
        try publish(mode ?? defaultMode, root: root)
        try setInheritance(mode == nil, root: root)
    }

    func synchronize(root: String) throws {
        guard !root.isEmpty, files.fileExists(atPath: root) else { return }
        let override = overrideMode(root: root)
        try publish(override ?? defaultMode, root: root)
        try setInheritance(override == nil, root: root)
    }

    private func setInheritance(_ inherited: Bool, root: String) throws {
        let path = inheritanceMarker(root: root)
        let exists = files.fileExists(atPath: path.path)
        if inherited && !exists {
            try Data().write(to: path, options: .atomic)
        } else if !inherited && exists {
            try files.removeItem(at: path)
        }
    }

    private func publish(_ mode: ProcessingOutputMode, root: String) throws {
        let path = marker(root: root)
        try files.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
        // Maintain compatibility with older processors that only read the pause marker.
        if mode == .full {
            if files.fileExists(atPath: path.path) { try files.removeItem(at: path) }
        } else if !files.fileExists(atPath: path.path) {
            try Data().write(to: path, options: .atomic)
        }
        let output = path.deletingLastPathComponent().appendingPathComponent("output-mode")
        if (try? String(contentsOf: output, encoding: .utf8)) != mode.rawValue {
            try Data(mode.rawValue.utf8).write(to: output, options: .atomic)
        }
    }

    private func inheritanceMarker(root: String) -> URL {
        URL(fileURLWithPath: root).appendingPathComponent("work/output-mode.inherited")
    }

    private func marker(root: String) -> URL {
        URL(fileURLWithPath: root).appendingPathComponent("work/live-previews.paused")
    }
}
