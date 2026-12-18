struct ProcessingTimeWarnings {
    let settings: ProcessingSettings

    // These are workload advisories, not duration estimates. Warn for additional
    // processing passes and large work budgets; do not flag every quality option.
    func message(for key: ProcessingSettingsKey) -> String? {
        switch key {
        case .computeBackend where settings.computeBackend == .cpu:
            return "CPU processing bypasses Metal acceleration. Automatic can be much faster on supported Macs."
        case .scaleInvariantFeatures where settings.scaleInvariantFeatures:
            return "Searches multiple image scales and orientations instead of a single corner-detection pass."
        case .featureWidth where settings.featureWidth >= 3000:
            return
                "Larger analysis images contain more pixels to process. Doubling width roughly quadruples the pixel count, up to the source resolution."
        case .featureLimit where settings.featureLimit >= 10000:
            return
                "Descriptor matching grows quadratically with the feature count. Doubling the features can require four times as many comparisons per pair."
        case .matchAllPairs where settings.matchAllPairs:
            return
                "Compares every photo with every other photo. Pair counts grow quadratically; use the overlap shortlist for a faster run."
        case .pairWindow where !settings.matchAllPairs && settings.pairWindow > 10:
            return
                "Adds more image pairs to match and verify for every photo. A smaller sequence window reduces this work."
        case .gpsPairNeighbours where !settings.matchAllPairs && settings.gpsPairNeighbours > 24:
            return "Adds more nearby image pairs to match and verify. A smaller GPS shortlist reduces this work."
        case .frustumPairNeighbours where !settings.matchAllPairs && settings.frustumPairNeighbours >= 64:
            return
                "Matches and verifies a larger overlap shortlist for every photo. Reduce this count for a faster run."
        case .guidedAlignmentPass where settings.guidedAlignmentPass:
            return
                "Runs another geometry-guided matching pass, verifies additional pairs, and refines the reconstruction again."
        case .bundleIterations where settings.bundleIterations >= 100:
            return "Allows a longer camera and point refinement solve. Processing stops early if it converges."
        case .depthBackend where settings.depthBackend == "metal-validated":
            return
                "Repeats every Metal depth search on the CPU for validation. Use Automatic or Metal for normal processing."
        case .depthBackend where settings.depthBackend == "cpu":
            return "Runs stereo depth searches on the CPU. Automatic or Metal can be much faster on supported Macs."
        case .depthWidth where settings.depthWidth >= 3072:
            return
                "Larger depth maps require more stereo searches and increase downstream cloud and fusion work. Doubling width roughly quadruples pixels, up to the source resolution."
        case .depthPlanes where settings.depthPlanes >= 192:
            return
                "Tests more candidate depths per pixel during the initial search. 192 samples is twice the default search budget."
        case .depthRefinementSamples where settings.depthRefinementSamples >= 18:
            return
                "Tests more candidate depths at every refinement level. 18 samples is twice the default refinement budget."
        case .depthNeighbours where settings.depthNeighbours >= 16:
            return
                "Forces more stereo views than the usual adaptive limit of 12, adding photo comparisons throughout depth estimation."
        case .recoverCliffDepth where settings.recoverCliffDepth:
            return
                "Adds fine-resolution searches and independent depth checks in extra views to recover missing rock detail."
        case .cloudNeighbours where settings.cloudNeighbours >= 32:
            return
                "Checks each depth sample against more neighbouring maps. 32 neighbours is twice the default checking budget."
        case .fusionVoxelSize where FusionVoxelPreset.needsDetailWarning(metres: settings.fusionVoxelSize):
            return
                "Fine voxels substantially increase fusion work and disk usage. Use Auto, 10 cm or 50 cm for a faster first pass."
        case .fusionDetailMultiplier where settings.fusionVoxelSize == 0 && settings.fusionDetailMultiplier >= 2:
            return
                "Requests finer automatic voxels, increasing fusion and meshing work until the processing budget limits resolution."
        case .meshCompleteSurface where settings.meshCompleteSurface:
            return
                "Adds surface reconstruction, photograph selection and geometry checks when filling missing surfaces."
        case .meshCloseHull where settings.meshCompleteSurface && settings.meshCloseHull:
            return "Forces surface completion even when no gaps are detected, and prepares a separate measurement hull."
        case .faceLimit where settings.faceLimit >= 4_000_000:
            return
                "Retaining more triangles increases downstream surface checks, UV chart generation and texturing work."
        case .textureCorrectLensFlare where settings.textureCorrectLensFlare:
            return
                "Analyses overlapping photographs and applies an additional correction pass. Similar-island reuse is also skipped."
        case .textureReuseIslands where islandReuseActive:
            return
                "Compares texture islands, tries another packing layout when matches are found, and rebakes photographs if reuse improves the atlas."
        case .textureJointSolve where settings.textureJointSolve:
            return
                "Solves adjacent UV islands together and checks distortion and overlaps. This adds processing work to reduce seams and form larger islands."
        case .vegetationTextureScale where settings.optimiseVegetation && settings.vegetationTextureScale < 1:
            return
                "Builds and packs additional candidate layouts to reduce vegetation detail. A scale of 1 skips these extra searches."
        case .texturePackingDivisor where packingGridSize > 2048:
            return
                "Searches a packing grid larger than 2,048 px. Automatic caps the grid at 2,048 px while preserving the atlas output size."
        case .textureSize where settings.processingKind == .model && settings.textureSize > 4096:
            return
                "An 8,192 px atlas has four times as many pixels as 4,096 px, increasing texture baking and image processing work."
        case .textureChartFaces where settings.textureChartFaces >= 2048:
            return
                "Larger UV charts require larger parameterization solves and can make chart generation substantially slower."
        case .processingKind where settings.processingKind == .lod:
            return "Builds and textures multiple scene graph levels and tiles instead of one model."
        case .lodDepth where settings.processingKind == .lod && settings.lodDepth > 2:
            return
                "Additional subdivision levels create more tiles to prepare, texture and export, even though each level shares a triangle budget."
        case .lodTextureSize where settings.processingKind == .lod && settings.lodTextureSize > 2048:
            return
                "A 4,096 px tile atlas has four times as many pixels as 2,048 px. Texture work is repeated across scene graph tiles."
        default:
            return nil
        }
    }

    private var packingGridSize: Int {
        let atlas = settings.processingKind == .lod ? min(settings.lodTextureSize, 4096) : settings.textureSize
        return settings.texturePackingDivisor == 0
            ? min(atlas, 2048) : atlas / max(1, settings.texturePackingDivisor)
    }

    private var islandReuseActive: Bool {
        let hasPhotoEditing =
            settings.textureCorrectLensFlare
            || !(settings.textureRestoration?.strokes.isEmpty ?? true)
        return settings.textureReuseIslands && !hasPhotoEditing
    }
}
