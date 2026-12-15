enum ProjectSettingsSection: Hashable, Identifiable {
    case quality
    case general
    case sceneUnderstanding
    case images
    case stage(PipelineStage)

    var id: String {
        switch self {
        case .quality: return "quality"
        case .general: return "general"
        case .sceneUnderstanding: return "sceneUnderstanding"
        case .images: return "images"
        case .stage(let stage): return stage.rawValue
        }
    }

    var title: String {
        switch self {
        case .quality: return "Processing quality"
        case .general: return "General processing"
        case .sceneUnderstanding: return "Scene Understanding"
        case .images: return "Images"
        case .stage(let stage): return stage.title
        }
    }

    var stage: PipelineStage? {
        if case .stage(let stage) = self { return stage }
        return nil
    }

    var requiresCustom: Bool {
        switch self {
        case .general, .stage: return true
        case .quality, .images, .sceneUnderstanding: return false
        }
    }
}
