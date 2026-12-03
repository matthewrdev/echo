import Foundation

enum ProcessingOutputMode: String, CaseIterable, Identifiable {
    case full, stages, final

    var id: String { rawValue }

    var title: String {
        switch self {
        case .full: "Live previews"
        case .stages: "Completed stages"
        case .final: "Final results"
        }
    }
}
