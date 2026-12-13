import Foundation

enum WorkspaceSheet: String, Identifiable {
    case coverage
    case guidedProcessing
    case refineRegion
    case processingQueue
    case qualityReport
    case measurement
    case photo, settings, georeference, hints, history, storage, performance, surveyExport, printExport,
        modelLodExport,
        terrain
    var id: String { rawValue }
    var title: String {
        switch self {
        case .coverage: return "Coverage strength"
        case .guidedProcessing: return "Guided reconstruction"
        case .refineRegion: return "Refine a region"
        case .processingQueue: return "Processing queue"
        case .qualityReport: return "Quality report"
        case .measurement: return "Mesh measurements"
        case .photo: return "Photograph & metadata"
        case .settings: return "Project settings"
        case .georeference: return "Georeference"
        case .hints: return "Placement hints"
        case .storage: return "Generated files & storage"
        case .history: return "Saved runs"
        case .performance: return "Performance trace"
        case .surveyExport: return "Survey point cloud"
        case .printExport: return "3MF print export"
        case .modelLodExport: return "Model levels of detail"
        case .terrain: return "Terrain stitching"
        }
    }
}
