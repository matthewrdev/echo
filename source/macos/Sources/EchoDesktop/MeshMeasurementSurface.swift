enum MeshMeasurementSurface: String, Decodable, CaseIterable, Identifiable {
    case model
    case hull = "inferredHull"

    var commandValue: String { self == .hull ? "hull" : "model" }

    var id: String { rawValue }

    var title: String {
        switch self {
        case .model: "Model"
        case .hull: "Inferred hull"
        }
    }

    var explanation: String {
        switch self {
        case .model:
            "Measures the visible model. Open surfaces have no enclosed volume."
        case .hull:
            "Measures a separately retained inferred shell. Generated closure can include an unobserved back and bottom. Explicit crop cuts remain open."
        }
    }
}
