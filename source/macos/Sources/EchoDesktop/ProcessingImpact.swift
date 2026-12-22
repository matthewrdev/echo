import Foundation

struct ProcessingImpact {
    func firstChangedStage(from old: ProcessingSettings, to new: ProcessingSettings) -> PipelineStage? {
        let old = old.effectiveSemanticSettings
        let new = new.effectiveSemanticSettings
        let oldMaterials = old.optimiseVegetation || old.recoverCliffDepth || old.excludeVegetationFromMatching
        let newMaterials = new.optimiseVegetation || new.recoverCliffDepth || new.excludeVegetationFromMatching
        let classificationChanged =
            old.semanticMode != new.semanticMode
            || ((new.semanticMode == .lightweight || new.semanticMode == .hybrid) && oldMaterials != newMaterials)
            || (new.semanticMode.usesTiles && old.semanticResolutionDivisor != new.semanticResolutionDivisor)
        let features =
            old.computeBackend != new.computeBackend || old.scaleInvariantFeatures != new.scaleInvariantFeatures
            || old.featureWidth != new.featureWidth
            || old.featureLimit != new.featureLimit
            || old.detectLines != new.detectLines || old.lineLimit != new.lineLimit
            || old.lineMinimumLength != new.lineMinimumLength
            || old.lineGradientThreshold != new.lineGradientThreshold || old.lineSplitRegions != new.lineSplitRegions
        if features { return .features }
        let matching =
            old.pairWindow != new.pairWindow || old.matchAllPairs != new.matchAllPairs
            || old.excludeVegetationFromMatching != new.excludeVegetationFromMatching
            || (new.excludeVegetationFromMatching && classificationChanged)
            || old.gpsPairNeighbours != new.gpsPairNeighbours || old.matchRatioThreshold != new.matchRatioThreshold
            || old.matchDistanceThreshold != new.matchDistanceThreshold
            || old.frustumPairNeighbours != new.frustumPairNeighbours
            || old.pairSearchDistance != new.pairSearchDistance
        if matching { return .matching }
        if old.guidedAlignmentPass != new.guidedAlignmentPass || old.bundleIterations != new.bundleIterations {
            return .alignment
        }
        let oldDirectMetal = old.depthBackend == "auto" || old.depthBackend == "metal"
        let newDirectMetal = new.depthBackend == "auto" || new.depthBackend == "metal"
        let depth =
            old.depthSuppressSky != new.depthSuppressSky || old.recoverCliffDepth != new.recoverCliffDepth
            || classificationChanged
            || oldDirectMetal != newDirectMetal || old.depthWidth != new.depthWidth
            || old.depthPlanes != new.depthPlanes
            || old.depthRefinementSamples != new.depthRefinementSamples || old.depthNeighbours != new.depthNeighbours
            || old.depthRangeAutomatic != new.depthRangeAutomatic
            || old.depthNear != new.depthNear || old.depthFar != new.depthFar
            || old.subjectDistanceMode != new.subjectDistanceMode
            || old.subjectDistanceLimit != new.subjectDistanceLimit
        if depth { return .depth }
        let cloud =
            old.cloudNeighbours != new.cloudNeighbours || old.cloudMinimumSupport != new.cloudMinimumSupport
            || old.cloudDepthTolerance != new.cloudDepthTolerance
            || old.cloudReprojectionTolerancePixels != new.cloudReprojectionTolerancePixels
            || old.cloudMinimumParallaxDegrees != new.cloudMinimumParallaxDegrees
        if cloud { return .cloud }
        let fusion =
            old.exclusionRegions != new.exclusionRegions || old.gpsPolygons != new.gpsPolygons
            || old.fusionDetailMultiplier != new.fusionDetailMultiplier
            || old.fusionMemoryBudgetMb != new.fusionMemoryBudgetMb
            || old.fusionVoxelSize != new.fusionVoxelSize
            || old.fusionAllowCoarserResolution != new.fusionAllowCoarserResolution
            || old.fusionIslandMode != new.fusionIslandMode
            || old.fusionIslandMinimumSizePercent != new.fusionIslandMinimumSizePercent
        if fusion { return .fusion }
        let tileGeometry =
            old.processingKind != new.processingKind
            || (old.processingKind == .lod
                && (old.lodDepth != new.lodDepth || old.effectiveLodTriangleBudgets != new.effectiveLodTriangleBudgets))
        let mesh =
            tileGeometry || old.optimiseVegetation != new.optimiseVegetation
            || old.vegetationMeshToleranceMultiplier != new.vegetationMeshToleranceMultiplier
            || old.faceLimit != new.faceLimit || old.meshIslandMode != new.meshIslandMode
            || old.meshCompleteSurface != new.meshCompleteSurface
            || old.meshCloseInteriorHoles != new.meshCloseInteriorHoles
            || old.meshMaximumHoleRadius != new.meshMaximumHoleRadius
            || old.meshCloseHull != new.meshCloseHull
            || old.meshIslandMinimumAreaPercent != new.meshIslandMinimumAreaPercent
        if mesh { return .mesh }
        let tileTextures = old.processingKind == .lod && old.lodTextureSize != new.lodTextureSize
        let texture =
            tileTextures || (old.colourGrade ?? ColourGrade()) != (new.colourGrade ?? ColourGrade())
            || old.texturePriority != new.texturePriority
            || old.textureRestoration != new.textureRestoration
            || old.textureCorrectLensFlare != new.textureCorrectLensFlare
            || old.vegetationTextureScale != new.vegetationTextureScale
            || (old.processingKind == .model && old.textureSize != new.textureSize)
            || old.textureJpegQuality != new.textureJpegQuality
            || old.textureChartFaces != new.textureChartFaces || old.textureChartAngle != new.textureChartAngle
            || old.textureJointSolve != new.textureJointSolve
            || old.textureSeamBlendPixels != new.textureSeamBlendPixels
            || old.textureColourEnhancement != new.textureColourEnhancement
            || old.textureGutter != new.textureGutter
            || old.texturePackingDivisor != new.texturePackingDivisor
            || old.textureReuseIslands != new.textureReuseIslands
            || old.textureReuseColourTolerance != new.textureReuseColourTolerance
            || old.textureReuseVariationTolerance != new.textureReuseVariationTolerance
            || old.textureSuppressSky != new.textureSuppressSky
            || old.textureSkyMarginPixels != new.textureSkyMarginPixels
        if texture { return .texture }
        if old.exportValidate != new.exportValidate { return .export }
        return nil
    }

    func firstChangedStage(from old: ProjectData, to new: ProjectData) -> PipelineStage? {
        var old = old
        var new = new
        let oldArtifact = old.catalog.artifacts.first { $0.id == (old.catalog.activeArtifactId ?? "default") }
        let newArtifact = new.catalog.artifacts.first { $0.id == (new.catalog.activeArtifactId ?? "default") }
        // Compare original input enablement, before run-only visibility filtering.
        if let ids = oldArtifact?.filterInputImageIds {
            let selected = Set(ids)
            for index in old.images.indices { old.images[index].enabled = selected.contains(old.images[index].id) }
        }
        if let ids = newArtifact?.filterInputImageIds {
            let selected = Set(ids)
            for index in new.images.indices { new.images[index].enabled = selected.contains(new.images[index].id) }
        }
        var changes: [PipelineStage] = []
        let filterEncoder = JSONEncoder()
        filterEncoder.outputFormatting = .sortedKeys
        let oldFilters = oldArtifact?.filters?.filter { $0.enabled && $0.kind != "clip" } ?? []
        let newFilters = newArtifact?.filters?.filter { $0.enabled && $0.kind != "clip" } ?? []
        if (try? filterEncoder.encode(oldFilters)) != (try? filterEncoder.encode(newFilters)) {
            changes.append(.features)
        }
        if !oldFilters.isEmpty || !newFilters.isEmpty {
            let areaIDs = Set((oldFilters + newFilters).flatMap(\.polygonIds))
            let changedAreas =
                (try? filterEncoder.encode(old.catalog.geoPolygons.filter { areaIDs.contains($0.id) }))
                != (try? filterEncoder.encode(new.catalog.geoPolygons.filter { areaIDs.contains($0.id) }))
            let changedDems =
                (try? filterEncoder.encode(old.catalog.demSources ?? []))
                != (try? filterEncoder.encode(new.catalog.demSources ?? []))
            if changedAreas || changedDems { changes.append(.features) }
            let oldSets = old.images.map { $0.sets.sorted() }
            let newSets = new.images.map { $0.sets.sorted() }
            if oldSets != newSets { changes.append(.features) }
        }
        for stage in PipelineStage.allCases {
            if old.stageRevisions?[stage.rawValue] != new.stageRevisions?[stage.rawValue] { changes.append(stage) }
        }
        if let settings = firstChangedStage(from: old.settings, to: new.settings) { changes.append(settings) }
        if old.images.filter(\.enabled).map(\.id).sorted() != new.images.filter(\.enabled).map(\.id).sorted() {
            changes.append(.features)
        }
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        let previous = Dictionary(uniqueKeysWithValues: old.images.filter(\.enabled).map { ($0.id, $0) })
        for image in new.images where image.enabled {
            guard let before = previous[image.id] else { continue }
            let changedImage =
                before.sourceHash != image.sourceHash || before.source != image.source
                || before.width != image.width || before.height != image.height
                || before.focalPixels != image.focalPixels
            if changedImage { changes.append(.features) }
            let changedPose =
                (try? encoder.encode(before.gps)) != (try? encoder.encode(image.gps))
                || (try? encoder.encode(before.attitude)) != (try? encoder.encode(image.attitude))
                || before.capturedAt != image.capturedAt
            if changedPose { changes.append(.matching) }
        }
        for type in ["camera", "tie", "overlap"] {
            let before = old.hints.filter { $0.enabled && $0.type == type }.sorted { $0.id < $1.id }
            let after = new.hints.filter { $0.enabled && $0.type == type }.sorted { $0.id < $1.id }
            if (try? encoder.encode(before)) != (try? encoder.encode(after)) {
                changes.append(.matching)
            }
        }
        return PipelineStage.allCases.first { changes.contains($0) }
    }

    func stages(from stage: PipelineStage) -> [PipelineStage] {
        Array(PipelineStage.allCases.drop { $0 != stage })
    }

    func warning(from stage: PipelineStage) -> String {
        "Needs rebuilding: " + stages(from: stage).map(\.shortTitle).joined(separator: " → ")
            + ". Saved runs remain available with their original inputs."
    }
}
