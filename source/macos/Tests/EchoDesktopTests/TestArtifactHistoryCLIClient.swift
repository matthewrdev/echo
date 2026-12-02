import Foundation

@testable import EchoDesktop

final class TestArtifactHistoryCLIClient: CLIClient {
    var latestStatus = "completed"
    var delayLatest = false
    private(set) var measuredRun: String?
    private(set) var measuredSurface: String?
    var hullAvailable = true

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        let command = Array(arguments.dropFirst(2))
        if command.prefix(2) == ["measure", "volume"] {
            measuredRun = command[3]
            measuredSurface = command.count >= 6 ? command[5] : "model"
            if measuredSurface == "hull" && !hullAvailable {
                throw CLIError(message: "This saved run has no retained measurement hull.")
            }
            return try JSONSerialization.data(withJSONObject: [
                "runId": command[3], "lengthUnit": "metres", "faces": 4, "components": 1,
                "boundaryEdges": 0, "nonManifoldEdges": 0, "windingConflicts": 0, "degenerateFaces": 0,
                "surfaceArea": 1, "enclosedVolume": 1, "closed": true, "volumeDefinition": "Enclosed volume",
                "surfaceKind": measuredSurface == "hull" ? "inferredHull" : "model",
                "sourceArtifact": measuredSurface == "hull"
                    ? "artifacts/mesh/default/hull.json" : "artifacts/mesh/default/mesh.json",
            ])
        }
        if command.first == "inspect" {
            let selected = command[2] == "latest" ? "cliff-latest" : command[2]
            if delayLatest && command[2] == "latest" { try await Task.sleep(for: .milliseconds(50)) }
            return try JSONSerialization.data(withJSONObject: [
                "projectRoot": arguments[1], "project": project, "run": run(selected),
            ])
        }
        if command == ["run", "list"] {
            return try JSONSerialization.data(
                withJSONObject: ["cliff-latest", "default-latest", "default-old"].map {
                    [
                        "id": $0, "status": $0 == "cliff-latest" ? latestStatus : "completed", "target": "texture",
                        "created": "",
                    ]
                })
        }
        if command.prefix(2) == ["run", "status"] {
            return try JSONSerialization.data(withJSONObject: run(command[2]))
        }
        throw CLIError(message: "Unexpected test command: \(command)")
    }

    private var project: [String: Any] {
        [
            "id": "project", "name": "Project", "revision": 1, "images": [], "settings": [:], "hints": [],
            "catalog": [
                "artifacts": ["default", "cliff", "unprocessed"].map {
                    ["id": $0, "name": $0, "metadata": [:]] as [String: Any]
                },
                "geoPolygons": [], "terrainLayers": [],
            ],
        ]
    }

    private func run(_ id: String) -> [String: Any] {
        var snapshot = project
        var artifacts = ["features": "artifacts/features/shared"]
        if id == "cliff-latest" {
            var catalog = snapshot["catalog"] as! [String: Any]
            catalog["activeArtifactId"] = "cliff"
            snapshot["catalog"] = catalog
            artifacts["texture"] = "artifacts/texture/cliff"
        } else {
            // Old snapshots have no catalogue and belong to the default artefact.
            snapshot.removeValue(forKey: "catalog")
            if id == "default-old" {
                artifacts["cloud"] = "artifacts/cloud/default"
                artifacts["mesh"] = "artifacts/mesh/default"
            }
        }
        return [
            "id": id, "status": id == "cliff-latest" ? latestStatus : "completed",
            "target": "texture", "snapshot": snapshot, "storageVersion": 3, "artifacts": artifacts,
        ]
    }
}
