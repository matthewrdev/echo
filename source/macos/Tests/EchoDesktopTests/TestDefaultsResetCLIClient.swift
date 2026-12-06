import Foundation

@testable import EchoDesktop

actor TestDefaultsResetCLIClient: CLIClient {
    private let fails: Bool
    private var reset = false
    private(set) var requests: [[String]] = []

    init(fails: Bool = false) { self.fails = fails }

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        requests.append(arguments)
        let command = Array(arguments.dropFirst(2))
        if command == ["config", "reset"] {
            if fails { throw CLIError(message: "Reset failed") }
            reset = true
            return Data("{}".utf8)
        }
        if command == ["run", "list"] { return Data("[]".utf8) }
        let project = try project()
        if command == ["project", "info"] { return try JSONSerialization.data(withJSONObject: project) }
        if command.first == "inspect" {
            return try JSONSerialization.data(withJSONObject: ["projectRoot": arguments[1], "project": project])
        }
        throw CLIError(message: "Unexpected command: \(command)")
    }

    private func project() throws -> [String: Any] {
        var settings = ProcessingSettings()
        settings.featureWidth = reset ? 1777 : 1000
        settings.processingKind = reset ? .model : .lod
        let encoded = try JSONSerialization.jsonObject(with: JSONEncoder().encode(settings))
        var artifact: [String: Any] = ["id": "detail", "name": "Detail", "metadata": [:]]
        if !reset { artifact["settings"] = encoded }
        return [
            "id": "project", "name": "Project", "revision": reset ? 2 : 1,
            "images": [], "hints": [], "settings": encoded,
            "catalog": [
                "artifacts": [["id": "default", "name": "Default", "metadata": [:]], artifact],
                "geoPolygons": [], "terrainLayers": [],
            ],
        ]
    }
}
