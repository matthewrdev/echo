struct SettingsSearchItem: Identifiable {
    let key: ProcessingSettingsKey
    let stage: PipelineStage?
    let title: String
    let concepts: String

    var id: String { (stage?.rawValue ?? "general") + "." + key.rawValue }
    var sectionTitle: String { stage?.title ?? "General processing" }

    func unavailableReason(settings: ProcessingSettings, sceneGraphEnabled: Bool) -> String? {
        let sceneGraphBudget = [ProcessingSettingsKey.lodDepth, .faceLimit, .lodTriangleBudgets, .lodTextureSize]
            .contains(key)
        let sceneGraphControl = stage == nil && sceneGraphBudget
        if sceneGraphControl && (!sceneGraphEnabled || settings.processingKind != .lod) {
            return "Enable Scene graph in Echo Settings → Alpha features, then turn on Build a scene graph."
        }
        switch key {
        case .processingKind where !sceneGraphEnabled && settings.processingKind != .lod:
            return "Enable Scene graph in Echo Settings → Alpha features to use this option."
        case .lineLimit, .lineMinimumLength, .lineGradientThreshold, .lineSplitRegions:
            return settings.detectLines ? nil : "Turn on Detect line segments and junctions to edit this setting."
        case .pairWindow, .gpsPairNeighbours, .frustumPairNeighbours, .pairSearchDistance:
            return settings.matchAllPairs ? "Turn off Compare every image pair to use the shortlist settings." : nil
        case .subjectDistanceLimit:
            return settings.subjectDistanceMode == .manual
                ? nil : "Choose Custom for Subject distance limit to edit this setting."
        case .depthNear, .depthFar:
            return settings.depthRangeAutomatic ? "Turn off Automatic depth range to set manual distances." : nil
        case .fusionDetailMultiplier:
            return settings.fusionVoxelSize == 0
                ? nil : "Choose Auto for Target voxel size to use the detail multiplier."
        case .fusionAllowCoarserResolution:
            return settings.fusionVoxelSize == 0
                ? "Choose an explicit Target voxel size to edit this setting. Auto already allows coarser voxels." : nil
        case .meshCloseHull:
            return settings.meshCompleteSurface ? nil : "Turn on Infer missing surfaces to keep a measurement hull."
        case .vegetationMeshToleranceMultiplier, .vegetationTextureScale:
            return settings.optimiseVegetation
                ? nil : "Turn on Optimise vegetation in Surface mesh to edit this setting."
        case .textureReuseColourTolerance, .textureReuseVariationTolerance:
            return settings.textureReuseIslands ? nil : "Turn on Reuse similar islands to edit this setting."
        case .textureSize:
            return settings.processingKind == .model
                ? nil : "Scene graph runs use Tile textures in General processing instead."
        case .textureSkyMarginPixels:
            return settings.textureSuppressSky ? nil : "Turn on Reduce sky colour bleed to edit this setting."
        case .fusionIslandMinimumSizePercent:
            return settings.fusionIslandMode == .small
                ? nil : "Choose Trim small regions for Region cleanup to edit this setting."
        case .meshIslandMinimumAreaPercent:
            return settings.meshIslandMode == .small
                ? nil : "Choose Trim small regions for Surface cleanup to edit this setting."
        case .texturePriority:
            return "Edit painted priorities with the Texture priority tool in the point cloud viewer."
        default:
            return nil
        }
    }
}
