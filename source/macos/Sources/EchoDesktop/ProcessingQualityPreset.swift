enum ProcessingQualityPreset: String, CaseIterable, Identifiable {
    case fast = "Fast"
    case balanced = "Balanced"
    case detailed = "Detailed"

    var id: String { rawValue }

    var configuration: ProcessingQualityConfiguration {
        var result = ProcessingQualityConfiguration()
        switch self {
        case .fast:
            result.depthWidth = 1024
            result.depthPlanes = 64
            result.depthRefinementSamples = 5
            result.fusionDetailMultiplier = 0.25
            result.faceLimit = 200_000
            result.textureSize = 2048
            result.lodTextureSize = 1024
            result.meshCompleteSurface = false
            result.optimiseVegetation = false
        case .balanced:
            result.faceLimit = 400_000
            result.textureSize = 4096
        case .detailed:
            result.depthWidth = 4096
            result.depthPlanes = 128
            result.depthRefinementSamples = 13
            result.depthNeighbours = 5
            result.fusionDetailMultiplier = 1
            result.faceLimit = 500_000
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
                "Quick previews with coarser depth and an observed surface. Skips inferred completion and extra texture layout searches."
        case .balanced:
            return
                "Everyday processing with finer depth and inferred surface completion. Keeps expensive texture layout searches off."
        case .detailed:
            return
                "Finer depth and a larger mesh budget. Enables joint UV solving and island reuse; takes more time and memory."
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
