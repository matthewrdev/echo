import EchoMobile
import SwiftUI

struct StageSettingsEditor: View {
    let stage: PipelineStage
    @Binding var settings: ProcessingSettings
    @Environment(\.settingsSearch) private var search
    let imageCount: Int
    var depthRangePreview: AnyView? = nil

    private var showsReuseTolerances: Bool {
        let matchedTolerance =
            search.matches(.textureReuseColourTolerance) || search.matches(.textureReuseVariationTolerance)
        return settings.textureReuseIslands || matchedTolerance
    }

    private func warning(_ key: ProcessingSettingsKey) -> String? {
        ProcessingTimeWarnings(settings: settings).message(for: key)
    }

    private func settingLabel(_ title: String, _ key: ProcessingSettingsKey) -> some View {
        ProcessingSettingLabel(title: title, warning: warning(key))
    }

    var body: some View {
        Form {
            switch stage {
            case .features:
                Picker(selection: $settings.computeBackend) {
                    Text("Automatic (prefer Metal)").tag(ComputeBackend.auto)
                    Text("CPU").tag(ComputeBackend.cpu)
                    Text("Metal").tag(ComputeBackend.metal)
                } label: {
                    settingLabel("Processing acceleration", .computeBackend)
                }
                .settingsSearchTarget(.computeBackend)
                Text(
                    "Applies across feature, matching, cloud, fusion, mesh and texture processing. Stereo depth has its own backend setting."
                )
                .font(.caption).foregroundStyle(.secondary)
                Toggle(isOn: $settings.scaleInvariantFeatures) {
                    settingLabel("Scale and rotation invariance", .scaleInvariantFeatures)
                }
                .settingsSearchTarget(.scaleInvariantFeatures)
                Text(
                    "Connects photos taken at different distances and angles. For cross-pass recovery, try at least 2000 px and 4000 features; this budget also limits the second alignment pass."
                )
                .font(.caption).foregroundStyle(.secondary)
                Toggle("Detect line segments and junctions", isOn: $settings.detectLines)
                    .settingsSearchTarget(.detectLines)
                IntegerSettingSlider(title: "Maximum line segments", value: $settings.lineLimit, range: 1...5000)
                    .settingsSearchTarget(.lineLimit)
                    .disabled(!settings.detectLines)
                IntegerSettingSlider(
                    title: "Minimum line length (px)", value: $settings.lineMinimumLength, range: 8...1000
                )
                .settingsSearchTarget(.lineMinimumLength)
                .disabled(!settings.detectLines)
                DecimalSettingSlider(
                    title: "Minimum edge contrast", value: $settings.lineGradientThreshold,
                    range: 0.001...0.2, step: 0.001
                )
                .settingsSearchTarget(.lineGradientThreshold).disabled(!settings.detectLines)
                Toggle("Recover straight sections of curved edges", isOn: $settings.lineSplitRegions)
                    .settingsSearchTarget(.lineSplitRegions)
                    .disabled(!settings.detectLines)
                Text(
                    "Lower contrast detects fainter edges and more noise. Length is measured at the analysis resolution."
                )
                .font(.caption).foregroundStyle(.secondary)
                IntegerSettingSlider(
                    title: "Analysis width (px)", value: $settings.featureWidth, range: 64...8192,
                    processingTimeWarning: warning(.featureWidth)
                )
                .settingsSearchTarget(.featureWidth)
                IntegerSettingSlider(
                    title: "Maximum features per photo", value: $settings.featureLimit, range: 32...20000,
                    processingTimeWarning: warning(.featureLimit)
                )
                .settingsSearchTarget(.featureLimit)
                Text(
                    "Corners and line junctions support alignment; line segments are for inspection only. Larger feature limits increase matching work quadratically."
                ).font(.callout).foregroundStyle(.secondary)
            case .matching:
                Toggle("Exclude vegetation from matching", isOn: $settings.excludeVegetationFromMatching)
                    .settingsSearchTarget(.excludeVegetationFromMatching)
                    .disabled(settings.semanticMode == .off)
                Text(
                    "Skips confidently identified vegetation in automatic point matches, including the guided pass. "
                        + "Uses the same optional segmentation model as depth and mesh."
                ).font(.caption).foregroundStyle(.secondary)
                Picker(selection: $settings.linkingMode) {
                    ForEach(PhotoLinkingMode.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                } label: {
                    settingLabel("Photo linking", .matchAllPairs)
                }
                .pickerStyle(.segmented)
                .settingsSearchTarget(.matchAllPairs)
                IntegerSettingSlider(
                    title: "Overlapping views per photo", value: $settings.frustumPairNeighbours, range: 0...100,
                    processingTimeWarning: warning(.frustumPairNeighbours)
                )
                .settingsSearchTarget(.frustumPairNeighbours)
                .disabled(settings.matchAllPairs)
                ViewSearchDistanceSetting(distance: $settings.pairSearchDistance)
                    .settingsSearchTarget(.pairSearchDistance).disabled(settings.matchAllPairs)
                Text(
                    "Smart prioritises overlapping views, GPS and altitude across all capture dates. It favours varied viewpoints and falls back to sequence when spatial data is unavailable."
                )
                .font(.caption).foregroundStyle(.secondary)
                IntegerSettingSlider(
                    title: settings.linkingMode == .smart ? "Sequence fallback window" : "Following images to compare",
                    value: $settings.pairWindow, range: 1...100,
                    processingTimeWarning: warning(.pairWindow)
                )
                .settingsSearchTarget(.pairWindow)
                .disabled(
                    settings.matchAllPairs)
                IntegerSettingSlider(
                    title: "Nearest GPS neighbours", value: $settings.gpsPairNeighbours, range: 0...100,
                    processingTimeWarning: warning(.gpsPairNeighbours)
                )
                .settingsSearchTarget(.gpsPairNeighbours)
                .disabled(settings.matchAllPairs)
                Text(
                    "All pairs: \((imageCount * max(0, imageCount - 1) / 2).formatted()) comparisons. Overlap and tie hints always add their pairs."
                ).font(.caption).foregroundStyle(.secondary)
                DecimalSettingSlider(
                    title: "Uniqueness ratio", value: $settings.matchRatioThreshold, range: 0.01...1, step: 0.01
                )
                .settingsSearchTarget(.matchRatioThreshold)
                DecimalSettingSlider(
                    title: "Maximum squared descriptor distance", value: $settings.matchDistanceThreshold,
                    range: 0.01...4, step: 0.01
                )
                .settingsSearchTarget(.matchDistanceThreshold)
                Text(
                    "Higher thresholds accept more matches, including false ones. Both use squared distances between normalized descriptors. Matches must be mutual nearest neighbours; alignment then checks geometry."
                ).font(.callout).foregroundStyle(.secondary)
            case .alignment:
                Toggle(isOn: $settings.guidedAlignmentPass) {
                    settingLabel("Guided second pass", .guidedAlignmentPass)
                }
                .settingsSearchTarget(.guidedAlignmentPass)
                Text(
                    "Finds and verifies additional matches using image geometry, then refines cameras and points. Each pair is checkpointed."
                )
                .font(.caption).foregroundStyle(.secondary)
                IntegerSettingSlider(
                    title: "Bundle-adjustment iterations", value: $settings.bundleIterations, range: 1...500,
                    processingTimeWarning: warning(.bundleIterations)
                )
                .settingsSearchTarget(.bundleIterations)
                Text(
                    "More iterations allow further refinement; the solve stops early on convergence. Extra iterations cannot repair incorrect matches or missing overlap."
                ).foregroundStyle(.secondary)
            case .depth:
                Picker(selection: $settings.depthBackend) {
                    Text("Automatic (prefer Metal)").tag("auto")
                    Text("Metal").tag("metal")
                    Text("CPU").tag("cpu")
                    Text("Metal with CPU validation").tag("metal-validated")
                } label: {
                    settingLabel("Compute backend", .depthBackend)
                }
                .settingsSearchTarget(.depthBackend)
                if settings.depthBackend == "auto" || settings.depthBackend == "metal" {
                    Text(
                        "Uses the GPU for faster depth processing, with CPU fallback if Metal is unavailable. Small numerical differences from CPU processing are expected."
                    ).font(.caption).foregroundStyle(.secondary)
                } else if settings.depthBackend == "metal-validated" {
                    Text(
                        "Checks every Metal search against the CPU and corrects any difference. This validation mode adds work; it is not a speed mode. Saved maps remain reusable; reset Depth to process them with Metal."
                    ).font(.caption).foregroundStyle(.secondary)
                }
                IntegerSettingSlider(
                    title: "Concurrent photos (0 = automatic)", value: $settings.depthConcurrency, range: 0...16
                )
                .settingsSearchTarget(.depthConcurrency)
                IntegerSettingSlider(
                    title: "Total CPU workers (0 = automatic)", value: $settings.depthWorkerThreads, range: 0...256
                )
                .settingsSearchTarget(.depthWorkerThreads)
                MemoryBudgetPicker(title: "Depth memory", megabytes: $settings.depthMemoryBudgetMb, exponents: 8...18)
                    .settingsSearchTarget(.depthMemoryBudgetMb)
                Text(
                    "Automatic uses the project’s working memory budget after reserving headroom and cache. Photo concurrency and CPU workers adapt to fit, without reducing image quality."
                )
                .font(.caption).foregroundStyle(.secondary)
                Text(
                    "Photos share CPU workers. Concurrency falls when estimated memory exceeds the budget; this is not a hard memory limit. These execution settings preserve saved maps."
                )
                .font(.caption).foregroundStyle(.secondary)
                IntegerSettingSlider(
                    title: "Map width (px)", value: $settings.depthWidth, range: 32...8192,
                    processingTimeWarning: warning(.depthWidth)
                )
                .settingsSearchTarget(.depthWidth)
                IntegerSettingSlider(
                    title: "Initial search samples", value: $settings.depthPlanes, range: 8...2048,
                    processingTimeWarning: warning(.depthPlanes)
                )
                .settingsSearchTarget(.depthPlanes)
                IntegerSettingSlider(
                    title: "Refinement samples per level", value: $settings.depthRefinementSamples, range: 3...128,
                    processingTimeWarning: warning(.depthRefinementSamples)
                )
                .settingsSearchTarget(.depthRefinementSamples)
                IntegerSettingSlider(
                    title: "Minimum stereo neighbours", value: $settings.depthNeighbours, range: 1...32,
                    processingTimeWarning: warning(.depthNeighbours)
                )
                .settingsSearchTarget(.depthNeighbours)
                Text(
                    "Chooses viewpoints that cover different parts of each photo. Adds views where needed, up to 12 or this minimum if higher, and updates coverage as depth refines."
                ).font(.caption).foregroundStyle(.secondary)
                SemanticResolutionSettings(settings: $settings)
                Toggle("Exclude sky from depth", isOn: $settings.depthSuppressSky)
                    .settingsSearchTarget(.depthSuppressSky)
                    .disabled(settings.semanticMode == .off)
                Text(
                    "Removes confidently identified sky and clouds from depth maps, preserving uncertain skyline boundaries. Requires the optional 228 MB model from Hugging Face described below."
                ).font(.caption).foregroundStyle(.secondary)
                Toggle(isOn: $settings.recoverCliffDepth) {
                    settingLabel("Recover missing cliff detail", .recoverCliffDepth)
                }
                .settingsSearchTarget(.recoverCliffDepth)
                .disabled(settings.semanticMode == .off)
                Text(
                    "Searches small rock gaps using finer photographs and additional views. Requires two independent depth confirmations; existing samples stay fixed. Uses the same optional Hugging Face model as sky exclusion."
                )
                .font(.caption).foregroundStyle(.secondary)
                ModelDependencyNotice()
                Picker("Subject distance limit", selection: $settings.subjectDistanceMode) {
                    Text("Automatic").tag(SubjectDistanceMode.auto)
                    Text("Custom").tag(SubjectDistanceMode.manual)
                    Text("Off").tag(SubjectDistanceMode.off)
                }
                .settingsSearchTarget(.subjectDistanceMode)
                if settings.subjectDistanceMode == .manual || search.matches(.subjectDistanceLimit) {
                    TextField(
                        "Maximum subject distance (m)", value: $settings.subjectDistanceLimit,
                        format: .number.grouping(.never)
                    )
                    .settingsSearchTarget(.subjectDistanceLimit)
                    .disabled(settings.subjectDistanceMode != .manual)
                    .textFieldStyle(.roundedBorder)
                }
                Text(
                    "Automatic uses the camera footprint and foreground observations to exclude distant background terrain. Custom sets a maximum camera depth; Off retains the full scene range. Manual near/far bounds take precedence over the automatic subject limit."
                ).font(.caption).foregroundStyle(.secondary)
                Toggle("Automatic depth range", isOn: $settings.depthRangeAutomatic)
                    .settingsSearchTarget(.depthRangeAutomatic)
                if settings.depthRangeAutomatic {
                    depthRangePreview
                    Text(
                        "Uses aligned scene points with a margin per photo, falling back to camera bounds."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
                if !settings.depthRangeAutomatic || search.matches(.depthNear) || search.matches(.depthFar) {
                    TextField("Nearest distance (m)", value: $settings.depthNear, format: .number.grouping(.never))
                        .settingsSearchTarget(.depthNear)
                        .disabled(settings.depthRangeAutomatic)
                        .textFieldStyle(.roundedBorder)
                    TextField("Farthest distance (m)", value: $settings.depthFar, format: .number.grouping(.never))
                        .settingsSearchTarget(.depthFar)
                        .disabled(settings.depthRangeAutomatic)
                        .textFieldStyle(.roundedBorder)
                }
                Text(
                    "For 4K photos, use 2048 px or source width for finer detail; 1024 px suits previews. Images are never upscaled. Refinement samples apply at each higher-resolution level. Distances require a metric reconstruction frame."
                ).foregroundStyle(.secondary)
            case .cloud:
                IntegerSettingSlider(
                    title: "CPU workers (0 = automatic)", value: $settings.cloudWorkerThreads, range: 0...256
                )
                .settingsSearchTarget(.cloudWorkerThreads)
                IntegerSettingSlider(
                    title: "Rows per batch", value: $settings.cloudBatchRows, range: 1...128
                )
                .settingsSearchTarget(.cloudBatchRows)
                Text(
                    "Rows run in parallel and merge in image order. Worker buffers use up to 64 MB, plus memory for depth maps and the cloud. These execution settings preserve saved results."
                ).font(.caption).foregroundStyle(.secondary)
                IntegerSettingSlider(
                    title: "Neighbours to check", value: $settings.cloudNeighbours, range: 1...64,
                    processingTimeWarning: warning(.cloudNeighbours)
                )
                .settingsSearchTarget(.cloudNeighbours)
                IntegerSettingSlider(
                    title: "Minimum supporting neighbours", value: $settings.cloudMinimumSupport,
                    range: 1...max(1, settings.cloudNeighbours)
                )
                .settingsSearchTarget(.cloudMinimumSupport)
                DecimalSettingSlider(
                    title: "Relative depth tolerance", value: $settings.cloudDepthTolerance, range: 0.001...0.1,
                    step: 0.001
                )
                .settingsSearchTarget(.cloudDepthTolerance)
                Text(
                    "0.01 means 1% depth agreement, with a two-pixel projected footprint as the minimum tolerance. Source resolution comes from Depth maps. Viewer support filters affect only the preview."
                ).foregroundStyle(.secondary)
                DecimalSettingSlider(
                    title: "Round-trip tolerance (depth-map px)",
                    value: $settings.cloudReprojectionTolerancePixels,
                    range: 0.1...10, step: 0.1
                )
                .settingsSearchTarget(.cloudReprojectionTolerancePixels)
                DecimalSettingSlider(
                    title: "Minimum viewing-ray angle (°)", value: $settings.cloudMinimumParallaxDegrees,
                    range: 0...10, step: 0.1
                )
                .settingsSearchTarget(.cloudMinimumParallaxDegrees)
                Text(
                    "Support must agree in depth and project back to the source pixel. Require two or more neighbours to reduce floating noise, at the risk of losing thin or sparsely captured surfaces. These checks cannot repair camera alignment."
                )
                .font(.caption).foregroundStyle(.secondary)
            case .fusion:
                FusionSettingsEditor(settings: $settings)
                Picker("Region cleanup", selection: $settings.fusionIslandMode) {
                    Text("Main hull").tag(IslandTrimMode.main)
                    Text("Trim small regions").tag(IslandTrimMode.small)
                    Text("Off (keep all regions)").tag(IslandTrimMode.off)
                }
                .settingsSearchTarget(.fusionIslandMode)
                if settings.fusionIslandMode == .small || search.matches(.fusionIslandMinimumSizePercent) {
                    DecimalSettingSlider(
                        title: "Minimum size (% of main region)", value: $settings.fusionIslandMinimumSizePercent,
                        range: 0...100, step: 0.1
                    )
                    .settingsSearchTarget(.fusionIslandMinimumSizePercent)
                    .disabled(settings.fusionIslandMode != .small)
                }
                Text(
                    "Main hull keeps the largest reconstruction region before surface cleanup. Trim small regions keeps regions above the minimum size. Off keeps all regions. Evidence cuts can leave several supported pieces of the main region."
                ).font(.caption).foregroundStyle(.secondary)
            case .mesh:
                Toggle(isOn: $settings.meshCompleteSurface) {
                    settingLabel("Infer missing surfaces", .meshCompleteSurface)
                }
                .settingsSearchTarget(.meshCompleteSurface)
                Text(
                    "Completes missing surfaces. Turn off to inspect the measured shape without inferred surface completion. Small local hole repairs still run. Changing this setting reuses fusion."
                ).font(.caption).foregroundStyle(.secondary)
                Toggle("Close interior holes", isOn: $settings.meshCloseInteriorHoles)
                    .settingsSearchTarget(.meshCloseInteriorHoles)
                    .disabled(!settings.meshCompleteSurface)
                HStack {
                    Text("Maximum hole radius (m)")
                    TextField("Unlimited", value: $settings.meshMaximumHoleRadius, format: .number)
                        .frame(width: 100)
                    if settings.meshMaximumHoleRadius == 0 {
                        Text("Unlimited").foregroundStyle(.secondary)
                    }
                }
                .settingsSearchTarget(.meshMaximumHoleRadius)
                .disabled(!settings.meshCompleteSurface || !settings.meshCloseInteriorHoles)
                Text(
                    "Closes enclosed gaps in the reconstructed surface even where photos cannot recover the missing shape. Use 0 for no size limit. Open scan edges and crop cuts stay open. Filled surfaces are inferred."
                ).font(.caption).foregroundStyle(.secondary)
                Toggle(isOn: $settings.meshCloseHull) {
                    settingLabel("Keep measurement hull", .meshCloseHull)
                }
                .settingsSearchTarget(.meshCloseHull)
                .disabled(!settings.meshCompleteSurface)
                Text(
                    "Saves a separate inferred shell for volume measurement, including an unobserved back and bottom. Interior hole filling is controlled separately above. Select Inferred hull explicitly when measuring. Explicit crop cuts remain open in both surfaces."
                ).font(.caption).foregroundStyle(.secondary)
                Toggle("Optimise vegetation", isOn: $settings.optimiseVegetation)
                    .settingsSearchTarget(.optimiseVegetation)
                    .disabled(settings.semanticMode == .off)
                Text(
                    "Flattens small-scale vegetation relief into a coarse canopy and merges nearby foliage layers, keeping rock and uncertain boundaries fixed. With surface completion enabled, also fills supported vegetation gaps. Requires the optional 228 MB model download described below."
                )
                .font(.caption).foregroundStyle(.secondary)
                ModelDependencyNotice()
                if settings.optimiseVegetation || search.matches(.vegetationMeshToleranceMultiplier) {
                    DecimalSettingSlider(
                        title: "Vegetation mesh tolerance multiplier",
                        value: $settings.vegetationMeshToleranceMultiplier, range: 1...4, step: 0.25
                    )
                    .settingsSearchTarget(.vegetationMeshToleranceMultiplier)
                    .disabled(settings.semanticMode == .off || !settings.optimiseVegetation)
                    Text(
                        "Sets the canopy scale relative to the existing vegetation triangles, with the scan voxel size as a minimum. Higher values produce a coarser canopy with fewer triangles. Rock and uncertain material boundaries keep their detail."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
                IntegerSettingSlider(
                    title: settings.processingKind == .lod ? "Working mesh triangle budget" : "Triangle budget",
                    value: $settings.workingMeshTriangleBudget, range: 1...10_000_000,
                    processingTimeWarning: warning(.faceLimit)
                )
                .settingsSearchTarget(.faceLimit)
                Text(
                    "Reduces the reconstructed surface while preserving shape and boundaries. Flat areas use fewer triangles; complex areas retain more. Changing this budget reuses fusion. Topology may prevent reaching very low budgets."
                ).foregroundStyle(.secondary)
                Picker("Surface cleanup", selection: $settings.meshIslandMode) {
                    Text("Main hull").tag(IslandTrimMode.main)
                    Text("Trim small regions").tag(IslandTrimMode.small)
                    Text("Off (keep all regions)").tag(IslandTrimMode.off)
                }
                .settingsSearchTarget(.meshIslandMode)
                if settings.meshIslandMode == .small || search.matches(.meshIslandMinimumAreaPercent) {
                    DecimalSettingSlider(
                        title: "Minimum area (% of main surface)", value: $settings.meshIslandMinimumAreaPercent,
                        range: 0...100, step: 0.1
                    )
                    .settingsSearchTarget(.meshIslandMinimumAreaPercent)
                    .disabled(settings.meshIslandMode != .small)
                }
                Text(
                    "Main hull keeps the largest connected surface before evidence cuts. Trim small regions keeps surfaces above the minimum area. Off keeps all surfaces. To retain detached regions throughout processing, also set Region cleanup to Off in Fusion."
                ).font(.caption).foregroundStyle(.secondary)
            case .texture:
                TexturePackingSettings(settings: $settings)
                Toggle(isOn: $settings.textureJointSolve) {
                    settingLabel("Joint island solving", .textureJointSolve)
                }
                .settingsSearchTarget(.textureJointSolve)
                Text(
                    "Can produce larger continuous UV islands with fewer seams. Adds processing time; islands stay separate where a join fails distortion or overlap checks. Changing this setting rebuilds Texture and Export."
                )
                .font(.caption).foregroundStyle(.secondary)
                Toggle(isOn: $settings.textureReuseIslands) {
                    settingLabel("Reuse similar islands", .textureReuseIslands)
                }
                .settingsSearchTarget(.textureReuseIslands)
                if showsReuseTolerances {
                    IntegerSettingSlider(
                        title: "Colour match tolerance", value: $settings.textureReuseColourTolerance, range: 0...32
                    )
                    .settingsSearchTarget(.textureReuseColourTolerance)
                    .disabled(!settings.textureReuseIslands)
                    IntegerSettingSlider(
                        title: "Detail tolerance", value: $settings.textureReuseVariationTolerance, range: 0...64
                    )
                    .settingsSearchTarget(.textureReuseVariationTolerance)
                    .disabled(!settings.textureReuseIslands)
                }
                Text(
                    "On by default. Matching colours and small texture patterns share atlas space, including rotated matches, freeing detail for other surfaces. Defaults: 3 levels for average colour matching and 6 for detail tolerance, on a 0–255 scale. Higher values allow more visible differences. High-priority islands stay unique. Reuse is skipped with photo restoration or lens flare correction, or when packing would reduce texture density."
                )
                .font(.caption).foregroundStyle(.secondary)
                Toggle(isOn: $settings.textureCorrectLensFlare) {
                    settingLabel("Lens flare correction", .textureCorrectLensFlare)
                }
                .settingsSearchTarget(.textureCorrectLensFlare)
                Text(
                    "Off by default. Uses overlapping photographs to reduce a consistent bright wash where detail survives. Uncertain or clipped areas stay unchanged. Adds processing time; does not alter source photographs."
                )
                .font(.caption).foregroundStyle(.secondary)
                Text(
                    settings.texturePriority == nil
                        ? "Paint texture priorities with the Texture priority tool in the point cloud viewer."
                        : "Painted texture priorities: \(settings.texturePriority?.strokes.count ?? 0) strokes. Edit them in the point cloud viewer."
                )
                .settingsSearchTarget(.texturePriority)
                .font(.caption).foregroundStyle(.secondary)
                if settings.optimiseVegetation || search.matches(.vegetationTextureScale) {
                    DecimalSettingSlider(
                        title: "Vegetation texture scale", value: $settings.vegetationTextureScale, range: 0.25...1,
                        step: 0.05,
                        processingTimeWarning: warning(.vegetationTextureScale)
                    )
                    .settingsSearchTarget(.vegetationTextureScale)
                    .disabled(settings.semanticMode == .off || !settings.optimiseVegetation)
                    Text(
                        "Defaults to 0.25, using about 6% as many texels per vegetation surface area before padding. Lower values reserve more space for rock; comparing additional layouts can add processing time. Uncertain faces retain full quality."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
                if settings.processingKind == .model || search.matches(.textureSize) {
                    VStack(alignment: .leading, spacing: 6) {
                        settingLabel("Atlas size (px)", .textureSize)
                        Picker("Atlas size (px)", selection: $settings.textureSize) {
                            ForEach([256, 512, 1024, 2048, 4096, 8192], id: \.self) { Text("\($0)").tag($0) }
                        }
                        .settingsSearchTarget(.textureSize)
                        .disabled(settings.processingKind != .model).pickerStyle(.segmented).labelsHidden()
                    }
                }
                IntegerSettingSlider(
                    title: "Maximum triangles per UV chart", value: $settings.textureChartFaces, range: 16...8192,
                    processingTimeWarning: warning(.textureChartFaces)
                )
                .settingsSearchTarget(.textureChartFaces)
                DecimalSettingSlider(
                    title: "Maximum chart normal angle (°)", value: $settings.textureChartAngle, range: 10...80,
                    step: 1
                )
                .settingsSearchTarget(.textureChartAngle)
                IntegerSettingSlider(title: "Island padding (px)", value: $settings.textureGutter, range: 1...16)
                    .settingsSearchTarget(.textureGutter)
                IntegerSettingSlider(title: "JPEG quality", value: $settings.textureJpegQuality, range: 25...100)
                    .settingsSearchTarget(.textureJpegQuality)
                DecimalSettingSlider(
                    title: "Colour finish", value: $settings.textureColourEnhancement, range: 0...1, step: 0.05
                )
                .settingsSearchTarget(.textureColourEnhancement)
                Text(
                    "Lifts midtones, adds gentle contrast and brings out muted colours in the exported texture. Start with 0.5; 0 preserves the photographic colours. Does not change geometry."
                ).font(.caption).foregroundStyle(.secondary)
                IntegerSettingSlider(
                    title: "Maximum seam softening (atlas px)", value: $settings.textureSeamBlendPixels, range: 0...16
                )
                .settingsSearchTarget(.textureSeamBlendPixels)
                Text(
                    "Softens colour transitions along photographic seams. The strip automatically narrows on small or thin islands to preserve their detail. This sets its maximum width; 0 disables it."
                ).font(.caption).foregroundStyle(.secondary)
                Toggle("Reduce sky colour bleed", isOn: $settings.textureSuppressSky)
                    .settingsSearchTarget(.textureSuppressSky)
                    .disabled(settings.semanticMode == .off)
                if settings.textureSuppressSky || search.matches(.textureSkyMarginPixels) {
                    IntegerSettingSlider(
                        title: "Skyline safety margin (source px)", value: $settings.textureSkyMarginPixels,
                        range: 1...64
                    )
                    .settingsSearchTarget(.textureSkyMarginPixels)
                    .disabled(settings.semanticMode == .off || !settings.textureSuppressSky)
                }
                Text(
                    "Detects smooth sky-coloured regions touching the top of a photo, then samples slightly inside the foreground near that edge. Start with 8 px. Larger margins can soften edge detail. This is a conservative heuristic; pale objects can be mistaken for sky and large projection errors need a geometry fix. Only Texture and Export are rebuilt."
                ).font(.caption).foregroundStyle(.secondary)
                Text(
                    "The atlas is square. Larger charts and wider angles reduce seams but can increase distortion. More pixels preserve detail; higher JPEG quality reduces compression loss and increases file size."
                ).foregroundStyle(.secondary)
            case .export:
                Toggle("Validate saved GLB", isOn: $settings.exportValidate)
                    .settingsSearchTarget(.exportValidate)
                Text(
                    "Packages the mesh, texture and georeference data. Mesh and Texture settings control detail. Validation reads back the saved file to check its structure."
                ).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .onChange(of: settings.cloudNeighbours) { _, count in
            settings.cloudMinimumSupport = min(settings.cloudMinimumSupport, count)
        }
    }
}
