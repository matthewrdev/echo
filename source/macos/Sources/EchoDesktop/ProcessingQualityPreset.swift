enum ProcessingQualityPreset: String, CaseIterable, Identifiable {
    case fast = "Fast"
    case balanced = "Balanced"
    case detailed = "Detailed"

    var id: String { rawValue }

    var configuration: ProcessingQualityConfiguration {
        var result = ProcessingQualityConfiguration()
        switch self {
        case .fast:
            result.semanticResolutionDivisor = 4
            result.depthWidth = 1024
            result.depthPlanes = 64
            result.depthRefinementSamples = 5
            result.depthNeighbours = 3
            result.fusionDetailMultiplier = 0.25
            result.faceLimit = 200_000
            result.textureSize = 2048
            result.lodTextureSize = 1024
            result.meshCompleteSurface = false
        case .balanced:
            break
        case .detailed:
            result.semanticMode = .full
            result.optimiseVegetation = true
            result.depthWidth = 4096
            result.depthPlanes = 160
            result.depthRefinementSamples = 17
            result.depthNeighbours = 5
            result.fusionDetailMultiplier = 1.5
            result.faceLimit = 650_000
            result.textureSize = 8192
            result.lodTextureSize = 4096
            result.textureJointSolve = true
            result.texturePackingDivisor = 2
            result.textureReuseIslands = true
        }
        return result
    }

    var summary: String {
        switch self {
        case .fast:
            return
                "Quick previews with quarter-resolution Lightweight classification, coarser depth and observed surfaces only."
        case .balanced:
            return
                "Everyday processing with half-resolution Lightweight classification and inferred surface completion. Vegetation optimisation is off."
        case .detailed:
            return
                "Half-resolution Full classification, vegetation optimisation and finer depth. Joint UV solving and island reuse take more time and memory."
        }
    }

    func applying(to settings: ProcessingSettings) -> ProcessingSettings {
        configuration.applying(to: settings)
    }

    func matches(_ settings: ProcessingSettings) -> Bool {
        configuration == ProcessingQualityConfiguration(settings: settings)
            && (settings.processingKind != .lod || settings.lodTriangleBudgets == nil)
    }
}
