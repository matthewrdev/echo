enum ProcessingSettingsKey: String, CodingKey {
    case excludeVegetationFromMatching
    case colourGrade
    case exclusionRegions, texturePriority, textureRestoration, textureCorrectLensFlare, gpsPolygons
    case processingKind, lodDepth, lodTextureSize, lodTriangleBudgets
    case processingMemoryMode, processingMemoryBudgetMb, processingDiskBudgetMb
    case optimiseVegetation, vegetationMeshToleranceMultiplier, vegetationTextureScale, recoverCliffDepth
    case computeBackend, depthBackend, depthSuppressSky, semanticMode, semanticResolutionDivisor
    case scaleInvariantFeatures, guidedAlignmentPass
    case frustumPairNeighbours, pairSearchDistance
    case detectLines, lineLimit, lineMinimumLength, lineGradientThreshold, lineSplitRegions
    case depthConcurrency, depthWorkerThreads, depthMemoryBudgetMb
    case cloudWorkerThreads, cloudBatchRows
    case fusionMemoryBudgetMb, fusionVoxelSize, fusionAllowCoarserResolution
    case cloudReprojectionTolerancePixels, cloudMinimumParallaxDegrees
    case depthRefinementSamples, depthNeighbours, depthRangeAutomatic
    case subjectDistanceMode, subjectDistanceLimit
    case texturePackingDivisor
    case textureJointSolve
    case textureReuseIslands, textureReuseColourTolerance, textureReuseVariationTolerance
    case textureSeamBlendPixels, textureColourEnhancement, textureChartFaces, textureChartAngle, textureGutter
    case meshCloseInteriorHoles, meshMaximumHoleRadius
    case meshCompleteSurface, meshCloseHull, meshIslandMode, meshIslandMinimumAreaPercent
    case fusionIslandMode, fusionIslandMinimumSizePercent, textureSuppressSky, textureSkyMarginPixels
    case featureWidth, bundleIterations, featureLimit, pairWindow, matchAllPairs, gpsPairNeighbours,
        matchRatioThreshold, matchDistanceThreshold, depthWidth, depthPlanes, depthNear, depthFar, cloudNeighbours,
        cloudMinimumSupport, cloudDepthTolerance, fusionDetailMultiplier, textureSize, textureJpegQuality, faceLimit,
        exportValidate, exportLod, exportLodDepth, exportLodTextureSize
}
