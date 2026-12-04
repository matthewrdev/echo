enum PhotoTrimmingPreset: String, CaseIterable, Identifiable {
    case conservative = "Conservative"
    case balanced = "Balanced"
    case aggressive = "Aggressive"

    var id: String { rawValue }

    var options: PhotoTrimmingOptions {
        var options = PhotoTrimmingOptions()
        switch self {
        case .conservative:
            options.horizontalPercent = 5
            options.altitudePercent = 2
            options.minimumOverlapPercent = 85
            options.minimumCaptureLikenessPercent = 80
        case .balanced:
            break
        case .aggressive:
            options.horizontalPercent = 20
            options.altitudePercent = 10
            options.minimumOverlapPercent = 65
            options.minimumCaptureLikenessPercent = 50
        }
        return options
    }
}
