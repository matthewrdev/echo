import Foundation

enum WorkspaceDestination: Equatable {
    case images
    case overview
    case regionImages
    case artifact(PipelineStage)

    var title: String {
        switch self {
        case .images: return "Images"
        case .overview: return "Overview"
        case .regionImages: return "Region images"
        case .artifact(let stage): return stage.title
        }
    }
}
