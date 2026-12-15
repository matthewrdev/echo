enum SemanticMode: String, Codable, CaseIterable {
    case full
    case off
    case singlePass
    case lightweight

    var usesTiles: Bool { self == .full || self == .lightweight }

    var explanation: String {
        switch self {
        case .off:
            "Skip photo classification. Sky suppression, vegetation filtering and cliff recovery stay disabled until you select another mode."
        case .singlePass:
            "Classify each photo once at 512 × 512. Small features and narrow gaps may be missed."
        case .lightweight:
            "Classify each photo once, then refine uncertain areas and boundaries in selected tiles. Small features may be missed."
        case .full:
            "Classify every tile at the selected resolution. Add a whole-photo pass for rock context when material classification is needed."
        }
    }
}
