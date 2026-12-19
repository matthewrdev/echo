import Foundation

public enum SemanticLabel: String, Codable, CaseIterable {
    case vegetation = "Vegetation"
    case rock = "Rock"
    case sky = "Sky"
    case mixed = "Mixed rock/vegetation"
    case unknown = "Unknown"

    /// Plain colour name for text legends.
    public var colourName: String {
        switch self {
        case .vegetation: return "green"
        case .rock: return "brown"
        case .sky: return "blue"
        case .mixed: return "yellow"
        case .unknown: return "grey"
        }
    }

    /// Display colour shared by the photo, dense-cloud, mesh and atlas views.
    public var colour: SIMD3<UInt8> {
        switch self {
        case .vegetation: return SIMD3(40, 200, 60)
        case .rock: return SIMD3(170, 120, 80)
        case .sky: return SIMD3(80, 150, 230)
        case .mixed: return SIMD3(230, 180, 40)
        case .unknown: return SIMD3(110, 110, 110)
        }
    }
}
