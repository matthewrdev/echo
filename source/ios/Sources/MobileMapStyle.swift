enum MobileMapStyle: String {
    case terrain
    case standard
    case satellite

    var title: String {
        switch self {
        case .terrain: "Terrain"
        case .standard: "Default"
        case .satellite: "Satellite"
        }
    }

    var style: String {
        switch self {
        case .terrain: "outdoors-v12"
        case .standard: "streets-v12"
        case .satellite: "satellite-v9"
        }
    }

    var symbol: String {
        switch self {
        case .terrain: "mountain.2.fill"
        case .standard: "map.fill"
        case .satellite: "globe.americas.fill"
        }
    }

    var next: MobileMapStyle {
        switch self {
        case .terrain: .standard
        case .standard: .satellite
        case .satellite: .terrain
        }
    }
}
