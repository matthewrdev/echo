struct ProcessingQualityConfiguration: Equatable {
    var semanticMode: SemanticMode
    var semanticResolutionDivisor: Int
    var depthWidth: Int
    var depthPlanes: Int
    var depthRefinementSamples: Int
    var depthNeighbours: Int
    var fusionVoxelSize: Double
    var fusionDetailMultiplier: Double
    var faceLimit: Int
    var textureSize: Int
    var lodTextureSize: Int
    var meshCompleteSurface: Bool
    var meshBoundaryTrim: BoundaryTrimMode
    var meshCloseHull: Bool
    var optimiseVegetation: Bool
    var vegetationTextureScale: Double
    var textureJointSolve: Bool
    var texturePackingDivisor: Int
    var textureReuseIslands: Bool

    init(settings: ProcessingSettings = ProcessingSettings()) {
        semanticMode = settings.semanticMode
        semanticResolutionDivisor = settings.semanticResolutionDivisor
        depthWidth = settings.depthWidth
        depthPlanes = settings.depthPlanes
        depthRefinementSamples = settings.depthRefinementSamples
        depthNeighbours = settings.depthNeighbours
        fusionVoxelSize = settings.fusionVoxelSize
        fusionDetailMultiplier = settings.fusionDetailMultiplier
        faceLimit = settings.faceLimit
        textureSize = settings.textureSize
        lodTextureSize = settings.lodTextureSize
        meshCompleteSurface = settings.meshCompleteSurface
        meshBoundaryTrim = settings.meshBoundaryTrim
        meshCloseHull = settings.meshCloseHull
        optimiseVegetation = settings.optimiseVegetation
        vegetationTextureScale = settings.vegetationTextureScale
        textureJointSolve = settings.textureJointSolve
        texturePackingDivisor = settings.texturePackingDivisor
        textureReuseIslands = settings.textureReuseIslands
    }

    func applying(to settings: ProcessingSettings) -> ProcessingSettings {
        var result = settings
        result.semanticMode = semanticMode
        result.semanticResolutionDivisor = semanticResolutionDivisor
        result.depthWidth = depthWidth
        result.depthPlanes = depthPlanes
        result.depthRefinementSamples = depthRefinementSamples
        result.depthNeighbours = depthNeighbours
        result.fusionVoxelSize = fusionVoxelSize
        result.fusionDetailMultiplier = fusionDetailMultiplier
        result.workingMeshTriangleBudget = faceLimit
        result.recalculateLodTriangleBudgets()
        result.textureSize = textureSize
        result.lodTextureSize = lodTextureSize
        result.meshCompleteSurface = meshCompleteSurface
        if settings.processingKind != .lod { result.meshBoundaryTrim = meshBoundaryTrim }
        result.meshCloseHull = meshCloseHull
        result.optimiseVegetation = optimiseVegetation
        result.vegetationTextureScale = vegetationTextureScale
        result.textureJointSolve = textureJointSolve
        result.texturePackingDivisor = texturePackingDivisor
        result.textureReuseIslands = textureReuseIslands
        return result
    }
}
