import AppKit

enum ArtifactExportGroup: String {
    case mesh, cloud, images
    case sceneGraph = "scene-graph"
    case guideTiles = "guide-tiles"
    case modelLods = "model-lods"

    var feature: FileDialogFeature {
        switch self {
        case .cloud: .pointCloudExport
        case .images: .imageExport
        case .mesh, .sceneGraph, .guideTiles, .modelLods: .meshExport
        }
    }

    @MainActor
    func destination(root: String, runID: String, format: String?, locations: FileDialogLocations) -> URL? {
        let name = [rawValue, format, String(runID.prefix(8))].compactMap { $0 }.joined(separator: "-")
        let panel = NSSavePanel()
        panel.title = "Export saved run"
        panel.prompt = "Export"
        panel.nameFieldStringValue = "Echo-\(name)"
        panel.message = "Choose a name and location for the new export folder."
        panel.canCreateDirectories = true
        let fallback = URL(fileURLWithPath: root).deletingLastPathComponent()
        return locations.choose(panel, for: feature, fallback: fallback)
    }

    func arguments(runID: String, destination: URL, format: String?, options: [String]) -> [String] {
        let formatOptions = format.map { ["--format", $0] } ?? []
        return ["export", rawValue, "--run", runID, "--output", destination.path] + formatOptions + options
    }
}
