enum ProjectSettingsSection: Hashable, Identifiable {
    case general
    case images
    case stage(PipelineStage)

    var id: String {
        switch self {
        case .general: return "general"
        case .images: return "images"
        case .stage(let stage): return stage.rawValue
        }
    }

    var title: String {
        switch self {
        case .general: return "General processing"
        case .images: return "Images"
        case .stage(let stage): return stage.title
        }
    }

    var stage: PipelineStage? {
        if case .stage(let stage) = self { return stage }
        return nil
    }
}
