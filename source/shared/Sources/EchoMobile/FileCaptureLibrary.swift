import CryptoKit
import Foundation

public final class FileCaptureLibrary: CaptureLibrary {
    private let root: URL
    private let files: FileManager

    public init(root: URL, files: FileManager) {
        self.root = root.resolvingSymlinksInPath()
        self.files = files
    }

    public func projects() throws -> [CaptureProject] {
        try files.createDirectory(at: root, withIntermediateDirectories: true)
        return try files.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)
            .filter { UUID(uuidString: $0.lastPathComponent) != nil }
            .map {
                try JSONDecoder().decode(
                    CaptureProject.self, from: Data(contentsOf: $0.appendingPathComponent("capture.json")))
            }
            .sorted { $0.created > $1.created }
    }

    public func create(name: String) throws -> CaptureProject {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let hasControlCharacters = name.unicodeScalars.contains { CharacterSet.controlCharacters.contains($0) }
        guard !name.isEmpty, name.count <= 80, !hasControlCharacters else {
            throw MobileError("Use a name between 1 and 80 characters without line breaks.")
        }
        let project = CaptureProject(name: name)
        let directory = root.appendingPathComponent(project.id.uuidString)
        try files.createDirectory(at: imagesDirectory(for: project), withIntermediateDirectories: true)
        do {
            try JSONEncoder().encode(project).write(
                to: directory.appendingPathComponent("capture.json"), options: .atomic)
        } catch {
            try? files.removeItem(at: directory)
            throw error
        }
        return project
    }

    public func rename(_ project: CaptureProject, to name: String) throws -> CaptureProject {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, name.count <= 80,
            !name.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) })
        else { throw MobileError("Use a name between 1 and 80 characters without line breaks.") }
        let directory = try projectDirectory(project)
        let path = directory.appendingPathComponent("capture.json")
        var current = try JSONDecoder().decode(CaptureProject.self, from: Data(contentsOf: path))
        guard current.id == project.id else { throw MobileError("Capture identity does not match.") }
        current.name = name
        try JSONEncoder().encode(current).write(to: path, options: .atomic)
        return current
    }

    public func remove(_ project: CaptureProject) throws {
        try files.removeItem(at: projectDirectory(project))
    }

    public func capturePath(in project: CaptureProject) throws -> CapturePath {
        let url = try projectDirectory(project).appendingPathComponent("capture-path.json")
        guard files.fileExists(atPath: url.path) else { return CapturePath() }
        let path = try JSONDecoder().decode(CapturePath.self, from: Data(contentsOf: url))
        guard path.segments.allSatisfy({ $0.allSatisfy { $0.valid && abs($0.latitude) <= 85 } }) else {
            throw MobileError("Invalid capture path.")
        }
        return path
    }

    public func saveCapturePath(_ path: CapturePath, in project: CaptureProject) throws {
        let url = try projectDirectory(project).appendingPathComponent("capture-path.json")
        try JSONEncoder().encode(path).write(to: url, options: [.atomic, .completeFileProtectionUnlessOpen])
    }

    public func fieldNotes(in project: CaptureProject) throws -> [FieldNote] {
        try FieldNoteStore(directory: projectDirectory(project), files: files).read()
    }

    public func saveFieldNotes(_ notes: [FieldNote], in project: CaptureProject) throws {
        try FieldNoteStore(directory: projectDirectory(project), files: files).save(notes)
    }

    public func photoGroups(in project: CaptureProject) throws -> CapturePhotoGroups {
        let path = try projectDirectory(project).appendingPathComponent("photo-groups.json")
        guard files.fileExists(atPath: path.path) else { return CapturePhotoGroups() }
        return try JSONDecoder().decode(CapturePhotoGroups.self, from: Data(contentsOf: path))
    }

    public func savePhotoGroups(_ groups: CapturePhotoGroups, in project: CaptureProject) throws {
        let path = try projectDirectory(project).appendingPathComponent("photo-groups.json")
        try JSONEncoder().encode(groups).write(to: path, options: .atomic)
    }

    public func removePhotos(_ selected: Set<URL>, from project: CaptureProject) throws {
        guard !selected.isEmpty else { return }
        let projectPath = try projectDirectory(project).resolvingSymlinksInPath()
        let directory = projectPath.appendingPathComponent("Images").resolvingSymlinksInPath()
        guard directory.deletingLastPathComponent().path == projectPath.path else {
            throw MobileError("Invalid capture image directory.")
        }
        let available = Set(try photos(in: project))
        for photo in selected {
            let values = try photo.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey])
            guard photo.deletingLastPathComponent().path == directory.path,
                values.isRegularFile == true, values.isSymbolicLink != true, available.contains(photo)
            else { throw MobileError("Choose a photograph belonging to this capture.") }
        }

        var groups = try photoGroups(in: project)
        groups.remove(selected)
        let removed = Set(selected.map(\.lastPathComponent))
        let selection = directory.deletingLastPathComponent().appendingPathComponent("preview-selection.json")
        if files.fileExists(atPath: selection.path) {
            let names = try JSONDecoder().decode([String].self, from: Data(contentsOf: selection))
            try JSONEncoder().encode(names.filter { !removed.contains($0) }).write(
                to: selection, options: .atomic)
        }
        let preview = previewURL(for: project)
        if files.fileExists(atPath: preview.path) { try files.removeItem(at: preview) }
        for photo in selected { try files.removeItem(at: photo) }
        try savePhotoGroups(groups, in: project)
    }

    private func projectDirectory(_ project: CaptureProject) throws -> URL {
        let directory = root.appendingPathComponent(project.id.uuidString)
        guard
            directory.resolvingSymlinksInPath().deletingLastPathComponent().path == root.resolvingSymlinksInPath().path
        else {
            throw MobileError("Invalid capture directory.")
        }
        return directory
    }

    public func photos(in project: CaptureProject) throws -> [URL] {
        try files.contentsOfDirectory(at: imagesDirectory(for: project), includingPropertiesForKeys: nil)
            .filter { ["jpg", "jpeg", "png", "heic", "heif"].contains($0.pathExtension.lowercased()) }
            .map { $0.resolvingSymlinksInPath() }
            .sorted { $0.lastPathComponent < $1.lastPathComponent }
    }

    public func add(_ data: Data, extension suffix: String, to project: CaptureProject) throws -> URL {
        let suffix = suffix.lowercased()
        guard ["jpg", "jpeg", "png", "heic", "heif"].contains(suffix),
            !data.isEmpty, data.count <= 40 * 1024 * 1024
        else { throw MobileError("Choose a JPEG, PNG or HEIC photo up to 40 MB.") }
        let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        if let existing = try photos(in: project).first(where: {
            $0.deletingPathExtension().lastPathComponent.hasSuffix(digest)
        }) {
            return existing
        }
        let timestamp = String(format: "%.6f", Date().timeIntervalSince1970)
        let url = imagesDirectory(for: project).appendingPathComponent(timestamp + "-" + digest + "." + suffix)
        try data.write(to: url, options: [.atomic, .completeFileProtectionUnlessOpen])
        // A preview belongs to the exact capture set, and must be regenerated after additions.
        let preview = previewURL(for: project)
        if files.fileExists(atPath: preview.path) { try files.removeItem(at: preview) }
        return url.resolvingSymlinksInPath()
    }

    public func imagesDirectory(for project: CaptureProject) -> URL {
        root.appendingPathComponent(project.id.uuidString).appendingPathComponent("Images")
    }

    public func previewURL(for project: CaptureProject) -> URL {
        root.appendingPathComponent(project.id.uuidString).appendingPathComponent("preview.usdz")
    }

    public func outputs(in project: CaptureProject) throws -> CaptureOutputs {
        let url = try projectDirectory(project).appendingPathComponent("outputs.json")
        guard files.fileExists(atPath: url.path) else { return CaptureOutputs() }
        return try JSONDecoder().decode(CaptureOutputs.self, from: Data(contentsOf: url))
    }

    public func saveOutputs(_ outputs: CaptureOutputs, in project: CaptureProject) throws {
        let url = try projectDirectory(project).appendingPathComponent("outputs.json")
        try JSONEncoder().encode(outputs).write(to: url, options: .atomic)
    }

    public func processingConfiguration(in project: CaptureProject) throws -> CaptureProcessingConfiguration {
        let catalog = try outputs(in: project)
        if let active = catalog.active {
            return catalog.configurations[active.id] ?? CaptureProcessingConfiguration()
        }
        let url = root.appendingPathComponent(project.id.uuidString).appendingPathComponent("processing.json")
        guard files.fileExists(atPath: url.path) else { return CaptureProcessingConfiguration() }
        return try JSONDecoder().decode(CaptureProcessingConfiguration.self, from: Data(contentsOf: url))
    }

    public func saveProcessingConfiguration(_ configuration: CaptureProcessingConfiguration, in project: CaptureProject)
        throws
    {
        if let polygon = configuration.polygon { try polygon.validate() }
        var catalog = try outputs(in: project)
        if catalog.active != nil {
            try catalog.configure(configuration)
            try saveOutputs(catalog, in: project)
            return
        }
        let url = root.appendingPathComponent(project.id.uuidString).appendingPathComponent("processing.json")
        try JSONEncoder().encode(configuration).write(to: url, options: .atomic)
    }

    public func previewSelection(in project: CaptureProject) throws -> [URL] {
        let photos = try photos(in: project)
        if let output = try outputs(in: project).active {
            if let ids = output.imageIds {
                let selection = Set(ids)
                return photos.filter { selection.contains(SharedOutput.photoID($0)) }
            }
            return PhotoBudgetSelector.select(
                photos, budget: try processingConfiguration(in: project).settings.photoLimit)
        }
        let path = root.appendingPathComponent(project.id.uuidString).appendingPathComponent("preview-selection.json")
        guard files.fileExists(atPath: path.path) else {
            return PhotoBudgetSelector.select(
                photos, budget: try processingConfiguration(in: project).settings.photoLimit)
        }
        let names = Set(try JSONDecoder().decode([String].self, from: Data(contentsOf: path)))
        return Array(photos.filter { names.contains($0.lastPathComponent) }.prefix(LocalProcessingLimits.maximumPhotos))
    }

    public func savePreviewSelection(_ selected: [URL], in project: CaptureProject) throws {
        let available = Set(try photos(in: project))
        let selection = Set(selected)
        guard selection.count <= LocalProcessingLimits.maximumPhotos, selection.isSubset(of: available) else {
            throw MobileError("Choose up to 200 photographs from this capture.")
        }
        let previous = Set(try previewSelection(in: project))
        var catalog = try outputs(in: project)
        if let index = catalog.outputs.firstIndex(where: { $0.id == catalog.activeID }) {
            if previous == selection { return }
            let availableIDs = Set(available.map(SharedOutput.photoID))
            let missing = Set(catalog.outputs[index].imageIds ?? []).subtracting(availableIDs)
            catalog.outputs[index].imageIds = missing.union(selection.map(SharedOutput.photoID)).sorted()
            try saveOutputs(catalog, in: project)
        } else {
            let path = root.appendingPathComponent(project.id.uuidString).appendingPathComponent(
                "preview-selection.json")
            try JSONEncoder().encode(selection.map(\.lastPathComponent).sorted()).write(to: path, options: .atomic)
        }
        let preview = previewURL(for: project)
        if selection != previous, files.fileExists(atPath: preview.path) { try files.removeItem(at: preview) }
    }
}
