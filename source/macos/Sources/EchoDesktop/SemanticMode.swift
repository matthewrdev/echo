enum SemanticMode: String, Codable, CaseIterable {
    case full
    case off
    case singlePass
    case lightweight
    case hybrid
    case optimisedSky

    var usesResolution: Bool { self != .off && self != .singlePass }
    var usesAdaptiveMaterials: Bool { self == .lightweight || self == .hybrid || self == .optimisedSky }

    var explanation: String {
        switch self {
        case .optimisedSky:
            "Detect sky once per photo, refine the edges using local colours and protect foreground detail seen by multiple cameras."
        case .off:
            "Skip photo classification. Sky suppression, vegetation filtering and cliff recovery stay disabled until you select another mode."
        case .singlePass:
            "Classify each photo once at 512 × 512. Small features and narrow gaps may be missed."
        case .lightweight:
            "Classify each photo once, then refine uncertain areas and boundaries in selected tiles. Small features may be missed."
        case .hybrid:
            "Refine sky edges using photo colours and protect foreground features measured in multiple views. Vegetation and cliff recovery use Lightweight classification."
        case .full:
            "Classify every tile at the selected resolution. Add a whole-photo pass for rock context when material classification is needed."
        }
    }
}
