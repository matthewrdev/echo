import Foundation

struct PhotoFolderImportRequest: Identifiable {
    let id = UUID()
    let projectRoot: String
    let projectName: String
    var entries: [PhotoFolderImportEntry]

    init(directories: [URL], projectRoot: String, projectName: String) throws {
        guard !directories.isEmpty else { throw CLIError(message: "Choose at least one photo folder.") }
        var seen: Set<String> = []
        var entries: [PhotoFolderImportEntry] = []
        for directory in directories {
            guard directory.isFileURL, try directory.resourceValues(forKeys: [.isDirectoryKey]).isDirectory == true
            else {
                throw CLIError(message: "Drop folders of images. \(directory.lastPathComponent) is not a local folder.")
            }
            let resolved = directory.resolvingSymlinksInPath().standardizedFileURL
            if seen.insert(resolved.path).inserted {
                entries.append(PhotoFolderImportEntry(directory: resolved, setName: directory.lastPathComponent))
            }
        }
        self.projectRoot = projectRoot
        self.projectName = projectName
        self.entries = entries
    }
}
