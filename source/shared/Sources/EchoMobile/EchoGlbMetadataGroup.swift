import Foundation

public enum EchoGlbMetadataGroup: String, CaseIterable, Identifiable, Sendable {
    case placement = "Location and coordinates"
    case provenance = "Project and run"
    case quality = "Quality"
    case notes = "Notes"

    public var id: String { rawValue }

    public var keys: [String] {
        switch self {
        case .placement:
            return [
                "coordinateSpace", "frame", "axisConvention", "units", "scaleKnown", "georeferenced", "origin",
                "localToEcefRowMajor", "verticalDatum", "absoluteElevationKnown",
            ]
        case .provenance: return ["provenance"]
        case .quality: return ["quality"]
        case .notes: return ["warnings"]
        }
    }

    public func values(in metadata: Data) -> [String: Any] {
        guard let object = try? JSONSerialization.jsonObject(with: metadata) as? [String: Any] else { return [:] }
        return object.filter { keys.contains($0.key) }
    }
}
