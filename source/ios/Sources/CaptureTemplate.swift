enum CaptureTemplate: String, CaseIterable {
    case general = "General"
    case cliff = "Cliff"
    case building = "Building"
    case object = "Small object"
    case terrain = "Terrain"
    case interior = "Interior"

    var hint: String {
        switch self {
        case .general: return "Keep nearby details in adjacent views."
        case .cliff: return "Overlap horizontal passes and include angled views beneath ledges."
        case .building: return "Link adjacent façades with diagonal corner views."
        case .object: return "Circle the object in small steps at several heights."
        case .terrain: return "Overlap parallel passes and add a cross pass."
        case .interior: return "Link rooms with views on both sides of doorways."
        }
    }

    var minimumShift: Double {
        switch self {
        case .object, .interior: return 0.045
        case .cliff, .building: return 0.08
        case .general, .terrain: return 0.10
        }
    }
}
