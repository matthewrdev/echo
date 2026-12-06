struct ProcessingQualityConfiguration: Equatable {
    var depthWidth = 2048
    var depthPlanes = 96
    var depthRefinementSamples = 9
    var depthNeighbours = 3
    var fusionVoxelSize = 0.0
    var fusionDetailMultiplier = 0.5
    var faceLimit = 1_000_000
    var textureSize = 8192
    var lodTextureSize = 2048
    var meshCompleteSurface = true
    var meshCloseHull = false
    var optimiseVegetation = true
    var vegetationTextureScale = 0.25
    var textureJointSolve = false
    var texturePackingDivisor = 0
    var textureReuseIslands = false

    init() {}

    init(settings: ProcessingSettings) {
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
        meshCloseHull = settings.meshCloseHull
        optimiseVegetation = settings.optimiseVegetation
        vegetationTextureScale = settings.vegetationTextureScale
        textureJointSolve = settings.textureJointSolve
        texturePackingDivisor = settings.texturePackingDivisor
        textureReuseIslands = settings.textureReuseIslands
    }

    func applying(to settings: ProcessingSettings) -> ProcessingSettings {
        var result = settings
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
        result.meshCloseHull = meshCloseHull
        result.optimiseVegetation = optimiseVegetation
        result.vegetationTextureScale = vegetationTextureScale
        result.textureJointSolve = textureJointSolve
        result.texturePackingDivisor = texturePackingDivisor
        result.textureReuseIslands = textureReuseIslands
        return result
    }
}
