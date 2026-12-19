import Foundation

@testable import EchoDesktop

final class TestPipelineGroupCLIClient: CLIClient {
    var enabledImages = 2
    private(set) var starts: [[String]] = []

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        let command = Array(arguments.dropFirst(2))
        if arguments.starts(with: ["jobs", "submit"]), let target = arguments.firstIndex(of: "--target") {
            starts.append(Array(arguments[target...]))
            return try JSONSerialization.data(withJSONObject: [
                "id": arguments[3], "project": arguments[5], "state": "completed", "submittedAt": "2026-12-20",
            ])
        }
        if command == ["run", "list"] {
            return Data("[]".utf8)
        }
        if command.first == "inspect" {
            let photos = (0..<2).map { index -> [String: Any] in
                [
                    "id": "photo-\(index)", "name": "Photo \(index + 1)", "source": "photo.jpg",
                    "preview": "preview.jpg", "width": 1024, "height": 768, "camera": "Camera",
                    "focalPixels": 800, "enabled": index < enabledImages, "sets": [], "metadata": [:],
                ]
            }
            return try JSONSerialization.data(withJSONObject: [
                "projectRoot": arguments[1],
                "project": [
                    "id": "group-test", "name": "Group test", "revision": 1, "images": photos,
                    "settings": [:], "hints": [], "catalog": ProjectFixture.catalog,
                ],
            ])
        }
        throw CLIError(message: "Unexpected test command: \(command)")
    }
}
