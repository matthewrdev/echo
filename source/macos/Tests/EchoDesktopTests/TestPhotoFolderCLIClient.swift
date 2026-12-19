import Foundation

@testable import EchoDesktop

actor TestPhotoFolderCLIClient: CLIClient {
    private(set) var imports: [[String]] = []
    private(set) var assignments: [[String]] = []
    var failingFolder: String?

    func fail(on folder: String) { failingFolder = folder }

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        let command = Array(arguments.dropFirst(2))
        if command.prefix(2) == ["images", "import"] {
            imports.append(command)
            if URL(fileURLWithPath: command[2]).lastPathComponent == failingFolder {
                throw CLIError(message: "Unreadable folder")
            }
            progress(#"{"type":"imageImported","name":"photo.jpg","count":1,"completed":1,"total":1,"skipped":0}"#)
            return Data("{}".utf8)
        }
        if command.prefix(2) == ["sets", "assign"] {
            assignments.append(command)
            return Data("{}".utf8)
        }
        if command == ["run", "list"] { return Data("[]".utf8) }
        if command == ["project", "info"] { return try JSONSerialization.data(withJSONObject: project) }
        if command.first == "inspect" {
            return try JSONSerialization.data(withJSONObject: ["projectRoot": arguments[1], "project": project])
        }
        throw CLIError(message: "Unexpected test command: \(command)")
    }

    private var project: [String: Any] {
        let photos: [[String: Any]] = imports.enumerated().map { index, command in
            [
                "id": "image-\(index)", "name": "Photo \(index)", "source": "photo.jpg", "preview": "",
                "width": 64, "height": 64, "camera": "Camera", "focalPixels": 64,
                "enabled": true, "sets": [command[4]], "metadata": [:],
            ]
        }
        return [
            "id": "folders", "name": "Folder project", "revision": 1,
            "images": photos, "settings": [:], "hints": [], "catalog": ProjectFixture.catalog,
        ]
    }
}
