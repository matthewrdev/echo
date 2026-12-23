/// Keep the original project strings and phone codes stable across display name changes.
public enum BoundaryTrimMode: String, Codable, CaseIterable, Sendable {
    case off
    case balanced
    case aggressive
    case subject
    case guide

    public var mobileCode: Int {
        switch self {
        case .off: return 0
        case .balanced: return 1
        case .aggressive: return 2
        case .subject: return 3
        case .guide: return 4
        }
    }

    public var title: String {
        switch self {
        case .off: return "Off"
        case .balanced: return "Conservative"
        case .aggressive: return "Aggressive"
        case .subject: return "Subject"
        case .guide: return "Subject & Surroundings"
        }
    }

    public var explanation: String {
        switch self {
        case .off: return "Skip boundary trimming. Surface cleanup can still remove disconnected regions."
        case .balanced: return "Trim weak outer edges while protecting narrow features and surrounding terrain."
        case .aggressive: return "Cut deeper into poorly observed edges. Narrow features may be lost."
        case .subject: return "Crop closely to where camera views overlap. This can remove off-centre terrain."
        case .guide:
            return "Keep a wider margin around the subject, including nearby terrain above, below and beside it."
        }
    }
}
