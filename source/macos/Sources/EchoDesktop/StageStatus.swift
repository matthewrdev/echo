import SwiftUI

enum StageStatus: String {
    case outdated = "Out of date"
    case awaitingValidation = "Saved · awaiting validation"
    case retained = "Saved from earlier run"
    case saved = "Saved"
    case livePreview = "Live preview"
    case partialPreview = "Partial preview"
    case processing = "Processing"
    case unprocessed = "Not processed"

    var symbol: String {
        switch self {
        case .outdated: "exclamationmark.triangle.fill"
        case .saved, .awaitingValidation, .retained: "checkmark.circle.fill"
        case .livePreview, .processing: "arrow.trianglehead.2.clockwise.rotate.90"
        case .partialPreview: "circle.lefthalf.filled"
        case .unprocessed: "circle"
        }
    }

    var color: Color {
        switch self {
        case .outdated: .orange
        case .saved, .awaitingValidation, .retained: .green
        case .livePreview, .processing: .accentColor
        case .unprocessed, .partialPreview: .secondary
        }
    }
}
