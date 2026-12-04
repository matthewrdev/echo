import Foundation

struct NewProjectRequest: Identifiable {
    let id = UUID()
    let photoFolders: [URL]

    init() {
        photoFolders = []
    }

    init(directories: [URL]) throws {
        let request = try PhotoFolderImportRequest(directories: directories, projectRoot: "", projectName: "")
        photoFolders = request.entries.map(\.directory)
    }

    var suggestedName: String { photoFolders.first?.lastPathComponent ?? "Untitled" }

    func destination(name: String, directory: URL) throws -> URL {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let stem = trimmed.lowercased().hasSuffix(".echo") ? String(trimmed.dropLast(5)) : trimmed
        let invalidName = stem.isEmpty || stem == "." || stem == ".."
        let invalidCharacters = trimmed.contains("/") || trimmed.contains(":") || trimmed.contains("\0")
        guard !invalidName, !invalidCharacters else {
            throw CLIError(message: "Enter a project name without slashes or colons.")
        }
        guard directory.isFileURL,
            try directory.resourceValues(forKeys: [.isDirectoryKey]).isDirectory == true
        else {
            throw CLIError(message: "Choose an available folder for your new project.")
        }
        let destination = directory.appendingPathComponent(stem + ".echo", isDirectory: true)
        guard !FileManager.default.fileExists(atPath: destination.path) else {
            throw CLIError(
                message: "A file or folder named \(destination.lastPathComponent) already exists. Choose another name.")
        }
        let resolved = destination.resolvingSymlinksInPath().standardizedFileURL.path
        let insidePhotoFolder = photoFolders.contains {
            let source = $0.resolvingSymlinksInPath().standardizedFileURL.path
            return resolved == source || resolved.hasPrefix(source + "/")
        }
        guard !insidePhotoFolder else {
            throw CLIError(message: "Save the project outside the photo folders you are importing.")
        }
        return destination
    }
}
