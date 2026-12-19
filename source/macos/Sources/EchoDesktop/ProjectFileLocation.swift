import Foundation

enum ProjectFileLocation {
    static func root(_ url: URL) -> URL {
        let values = try? url.resourceValues(forKeys: [.isRegularFileKey])
        return values?.isRegularFile == true && url.pathExtension.lowercased() == "echo"
            ? url.deletingLastPathComponent() : url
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
        return files.count == 1 ? files[0] : nil
    }

    static func canonical(_ path: String) -> String {
        let url = URL(fileURLWithPath: path).resolvingSymlinksInPath()
        guard let file = manifest(in: url), file.pathExtension.lowercased() == "echo" else { return url.path }
        return file.resolvingSymlinksInPath().path
    }
}
