import Foundation

struct NewProjectRequest: Identifiable {
    let id = UUID()
    var importFromPhone = false
    var imageSets: [PhotoFolderImportEntry]

    var photoFolders: [URL] { imageSets.map(\.directory) }

    init() {
        imageSets = []
    }

    init(directories: [URL]) throws {
        let request = try PhotoFolderImportRequest(directories: directories, projectRoot: "", projectName: "")
        imageSets = request.entries
    }

    mutating func addPhotoFolders(_ directories: [URL]) throws {
        let request = try PhotoFolderImportRequest(directories: directories, projectRoot: "", projectName: "")
        let existing = Set(photoFolders.map { $0.resolvingSymlinksInPath().standardizedFileURL.path })
        imageSets.append(contentsOf: request.entries.filter { !existing.contains($0.directory.path) })
    }

    func validateImageSets() throws {
        var names: Set<String> = []
        for entry in imageSets {
            let name = entry.setName.trimmingCharacters(in: .whitespacesAndNewlines)
            let reservedName = name == "All sets" || name == "Ungrouped"
            let invalidName = name.isEmpty || name.rangeOfCharacter(from: .controlCharacters) != nil
            guard !invalidName, !reservedName else {
                throw CLIError(
                    message: "Enter an image set name other than All sets or Ungrouped, without control characters.")
            }
            guard names.insert(name).inserted else {
                throw CLIError(message: "An image set named \(name) already exists. Give each set a different name.")
            }
        }
        if !imageSets.isEmpty {
            _ = try PhotoFolderImportRequest(directories: photoFolders, projectRoot: "", projectName: "")
        }
    }

    var suggestedName: String { photoFolders.first?.lastPathComponent ?? "Untitled" }

    func destination(name: String, directory: URL) throws -> URL {
        try validateImageSets()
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
        let destination = directory.appendingPathComponent(stem, isDirectory: true)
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
        return destination.appendingPathComponent(stem + ".echo")
    }
}
