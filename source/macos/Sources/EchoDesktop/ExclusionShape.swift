import Foundation

enum ExclusionShape: String, Codable, CaseIterable, Sendable {
    case box, cylinder, projectedHull

    init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        let value = try container.decode(String.self)
        // Older CLI inspection responses used the C# enum spelling (for example, "Box").
        guard let shape = Self.allCases.first(where: { $0.rawValue.lowercased() == value.lowercased() }) else {
            throw DecodingError.dataCorruptedError(in: container, debugDescription: "Unknown crop shape: \(value)")
        }
        self = shape
    }

    var title: String {
        switch self {
        case .box: "Box"
        case .cylinder: "Cylinder"
        case .projectedHull: "Painted hull"
        }
    }
}
