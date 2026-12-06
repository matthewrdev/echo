import Foundation

enum ProjectFileLocation {
    static func root(_ url: URL) -> URL {
        let resolved = migrated(url)
        let values = try? resolved.resourceValues(forKeys: [.isRegularFileKey])
        return values?.isRegularFile == true && resolved.pathExtension.lowercased() == "echo"
            ? resolved.deletingLastPathComponent() : resolved
    }

    static func manifest(in url: URL) -> URL? {
        let directory = root(url)
        let entries =
            (try? FileManager.default.contentsOfDirectory(
                at: directory, includingPropertiesForKeys: [.isRegularFileKey])) ?? []
        let files = entries.filter {
            $0.pathExtension.lowercased() == "echo"
                && (try? $0.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile) == true
        }
        let legacy = directory.appendingPathComponent("project.bin")
        let hasLegacy = FileManager.default.fileExists(atPath: legacy.path)
        if files.count == 1 && !hasLegacy { return files[0] }
        return files.isEmpty && hasLegacy ? legacy : nil
    }

    static func canonical(_ path: String) -> String {
        let url = migrated(URL(fileURLWithPath: path)).resolvingSymlinksInPath()
        guard let file = manifest(in: url), file.pathExtension.lowercased() == "echo" else { return url.path }
        return file.resolvingSymlinksInPath().path
    }

    private static func migrated(_ url: URL) -> URL {
        guard !FileManager.default.fileExists(atPath: url.path), url.pathExtension.lowercased() == "echo" else {
            return url
        }
        let directory = url.deletingPathExtension()
        let file = directory.appendingPathComponent(directory.lastPathComponent + ".echo")
        return FileManager.default.fileExists(atPath: file.path) ? file : url
    }
}
