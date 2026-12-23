struct SettingsSearchCatalog {
    var items: [SettingsSearchItem] {
        [
            SettingsSearchItem(
                actionID: "semanticModel", section: .sceneUnderstanding, title: "Model availability",
                concepts: "semantic classification download cache offline model licensing attribution Hugging Face"),
            SettingsSearchItem(
                actionID: "processingOutputMode", section: .general, title: "Results during processing",
                concepts:
                    "working artifacts artefacts live previews completed stages final results global default override"),
            SettingsSearchItem(
                actionID: "processingQualityPreset", section: .quality, title: "Processing quality",
                concepts:
                    "preset presets fast balanced detailed custom speed quality performance 200k 400k 500k 2k 4k 8k"),
            SettingsSearchItem(
                actionID: "resetProcessingDefaults", section: .general, title: "Reset to defaults",
                concepts: "restore reset baseline default settings all stages project artefacts"),
            SettingsSearchItem(
                actionID: "captureLikeness", section: .images, title: "Capture likeness",
                concepts: "flight extent scale similarity heuristic oversampling redundant"),
            SettingsSearchItem(
                actionID: "trimmingGPS", section: .images, title: "GPS difference",
                concepts: "position horizontal distance metres meters tolerance"),
            SettingsSearchItem(
                actionID: "trimmingAltitude", section: .images, title: "Altitude difference",
                concepts: "height vertical elevation distance tolerance"),
            SettingsSearchItem(
                actionID: "trimmingFrustum", section: .images, title: "Frustum likeness",
                concepts: "camera field view footprint coverage likeness"),
            SettingsSearchItem(
                actionID: "trimSimilarPhotos", section: .images, title: "Trim matching images",
                concepts:
                    "image photo deduplicate deduplication duplicates similar trim discard sharpest restore selection"),
            SettingsSearchItem(
                key: .processingKind, stage: nil, title: "Build a scene graph",
                concepts:
                    "scene graph model lod level of detail hierarchy tiles tiled alpha experimental export multiple resolutions"
            ),
            SettingsSearchItem(
                key: .lodDepth, stage: nil, title: "Subdivision depth",
                concepts: "scene graph lod hierarchy levels tiles subdivision split complexity"),
            SettingsSearchItem(
                key: .faceLimit, stage: nil, title: "Working mesh triangle budget",
                concepts:
                    "scene graph triangles polygons faces geometry complexity simplification decimation detail lighter smaller model file size"
            ),
            SettingsSearchItem(
                key: .lodTriangleBudgets, stage: nil, title: "Level triangle budgets",
                concepts: "scene graph lod per level overview finest triangles polygons geometry simplify file size"),
            SettingsSearchItem(
                key: .lodTextureSize, stage: nil, title: "Tile textures",
                concepts: "scene graph lod atlas resolution pixels sharp sharper blurry blur detail quality file size"),
            SettingsSearchItem(
                key: .processingMemoryMode, stage: nil, title: "Storage",
                concepts: "memory ram disk paging paged in memory scratch swapping storage performance"),
            SettingsSearchItem(
                key: .processingMemoryBudgetMb, stage: nil, title: "RAM budget",
                concepts: "memory ram limit budget out of memory resources allocation crash"),
            SettingsSearchItem(
                key: .processingDiskBudgetMb, stage: nil, title: "Scratch disk budget (MiB)",
                concepts: "disk storage space temporary scratch cache paging limit budget"),
            SettingsSearchItem(
                key: .computeBackend, stage: .features, title: "Processing acceleration",
                concepts: "gpu cpu metal automatic hardware acceleration performance speed faster slow processing time"),
            SettingsSearchItem(
                key: .scaleInvariantFeatures, stage: .features, title: "Scale and rotation invariance",
                concepts:
                    "sift scales angles rotation distance viewpoint camera invariant features matching alignment recovery slow processing time"
            ),
            SettingsSearchItem(
                key: .detectLines, stage: .features, title: "Detect line segments and junctions",
                concepts: "edges lines corners junctions detection straight structures"),
            SettingsSearchItem(
                key: .lineLimit, stage: .features, title: "Maximum line segments",
                concepts: "edges lines detection count budget maximum"),
            SettingsSearchItem(
                key: .lineMinimumLength, stage: .features, title: "Minimum line length (px)",
                concepts: "edges lines length short long pixels detection"),
            SettingsSearchItem(
                key: .lineGradientThreshold, stage: .features, title: "Minimum edge contrast",
                concepts: "edges lines contrast faint weak noise threshold sensitivity"),
            SettingsSearchItem(
                key: .lineSplitRegions, stage: .features, title: "Recover straight sections of curved edges",
                concepts: "curves curved straight split edges segments recovery"),
            SettingsSearchItem(
                key: .featureWidth, stage: .features, title: "Analysis width (px)",
                concepts:
                    "photo image resolution pixels feature sharp sharper blurry detail quality faster slow processing time"
            ),
            SettingsSearchItem(
                key: .featureLimit, stage: .features, title: "Maximum features per photo",
                concepts:
                    "keypoints corners descriptors feature count budget matching quadratic faster slow processing time"),
            SettingsSearchItem(
                key: .excludeVegetationFromMatching, section: .sceneUnderstanding,
                title: "Exclude vegetation from matching",
                concepts: "trees grass leaves foliage plants vegetation remove ignore mask segmentation matches"),
            SettingsSearchItem(
                key: .matchAllPairs, stage: .matching, title: "Photo linking",
                concepts:
                    "smart sequential compare every image pair all pairs exhaustive matching comparisons quadratic faster slow processing time"
            ),
            SettingsSearchItem(
                key: .frustumPairNeighbours, stage: .matching, title: "Overlapping views per photo",
                concepts: "overlap frustum neighbours neighbors shortlist matching viewpoint different elevation tilt"),
            SettingsSearchItem(
                key: .pairSearchDistance, stage: .matching, title: "View search distance (m)",
                concepts: "matching overlap radius distance metres meters gps search nearby far auto automatic custom"),
            SettingsSearchItem(
                key: .pairWindow, stage: .matching, title: "Following images to compare",
                concepts: "matching sequence fallback sequential adjacent photos neighbours neighbors window"),
            SettingsSearchItem(
                key: .gpsPairNeighbours, stage: .matching, title: "Nearest GPS neighbours",
                concepts: "matching geographic gps location nearby neighbours neighbors shortlist"),
            SettingsSearchItem(
                key: .matchRatioThreshold, stage: .matching, title: "Uniqueness ratio",
                concepts: "matching descriptors ambiguity false matches ratio uniqueness threshold strict loose"),
            SettingsSearchItem(
                key: .matchDistanceThreshold, stage: .matching, title: "Maximum squared descriptor distance",
                concepts: "matching descriptors similarity distance threshold false matches strict loose"),
            SettingsSearchItem(
                key: .guidedAlignmentPass, stage: .alignment, title: "Guided second pass",
                concepts:
                    "alignment recovery reconnect disconnected photographs camera geometry guided matching refine faster slow processing time"
            ),
            SettingsSearchItem(
                key: .bundleIterations, stage: .alignment, title: "Bundle-adjustment iterations",
                concepts:
                    "alignment camera pose sparse points refinement optimization convergence solve iterations accuracy faster slow processing time"
            ),
            SettingsSearchItem(
                key: .depthBackend, stage: .depth, title: "Compute backend",
                concepts:
                    "gpu cpu metal automatic validated validation hardware acceleration performance speed faster slow processing time"
            ),
            SettingsSearchItem(
                key: .depthConcurrency, stage: .depth, title: "Concurrent photos (0 = automatic)",
                concepts: "depth parallel concurrent photos concurrency throughput speed faster performance"),
            SettingsSearchItem(
                key: .depthWorkerThreads, stage: .depth, title: "Total CPU workers (0 = automatic)",
                concepts: "depth cpu workers threads cores parallel concurrency throughput speed faster performance"),
            SettingsSearchItem(
                key: .depthMemoryBudgetMb, stage: .depth, title: "Depth memory",
                concepts: "depth ram memory limit budget resources out of memory crash"),
            SettingsSearchItem(
                key: .depthWidth, stage: .depth, title: "Map width (px)",
                concepts:
                    "depth resolution pixels sharp sharper blurry detail quality stereo faster slow processing time"),
            SettingsSearchItem(
                key: .depthPlanes, stage: .depth, title: "Initial search samples",
                concepts: "depth planes samples stereo initial search accuracy quality faster slow processing time"),
            SettingsSearchItem(
                key: .depthRefinementSamples, stage: .depth, title: "Refinement samples per level",
                concepts:
                    "depth samples stereo refinement multiscale detail accuracy quality faster slow processing time"),
            SettingsSearchItem(
                key: .depthNeighbours, stage: .depth, title: "Minimum stereo neighbours",
                concepts:
                    "depth stereo neighbours neighbors views comparisons coverage support faster slow processing time"),
            SettingsSearchItem(
                key: .depthSuppressSky, section: .sceneUnderstanding, title: "Exclude sky from depth",
                concepts: "sky clouds remove mask segmentation skyline background noise"),
            SettingsSearchItem(
                key: .semanticMode, section: .sceneUnderstanding, title: "Photo classification mode",
                concepts:
                    "semantic segmentation sky vegetation rock off optimised optimized lightweight adaptive hybrid single pass full"
            ),
            SettingsSearchItem(
                key: .semanticResolutionDivisor, section: .sceneUnderstanding, title: "Photo classification resolution",
                concepts:
                    "semantic segmentation classification vegetation shrubs bushes trees rock sky resolution ratio detail slow processing time"
            ),
            SettingsSearchItem(
                key: .recoverCliffDepth, section: .sceneUnderstanding, title: "Recover missing cliff detail",
                concepts:
                    "rock rocks cliff holes gaps fill missing detail recover fine resolution sharper slow processing time"
            ),
            SettingsSearchItem(
                key: .subjectDistanceMode, stage: .depth, title: "Subject distance limit",
                concepts: "depth subject distance background far terrain remove distant automatic custom off"),
            SettingsSearchItem(
                key: .subjectDistanceLimit, stage: .depth, title: "Maximum subject distance (m)",
                concepts: "depth subject distance metres meters limit background far terrain custom manual"),
            SettingsSearchItem(
                key: .depthRangeAutomatic, stage: .depth, title: "Automatic depth range",
                concepts: "depth near far distance bounds automatic manual range"),
            SettingsSearchItem(
                key: .depthNear, stage: .depth, title: "Nearest distance (m)",
                concepts: "depth near nearest foreground distance metres meters manual range bounds"),
            SettingsSearchItem(
                key: .depthFar, stage: .depth, title: "Farthest distance (m)",
                concepts: "depth far farthest background distance metres meters manual range bounds"),
            SettingsSearchItem(
                key: .cloudWorkerThreads, stage: .cloud, title: "CPU workers (0 = automatic)",
                concepts: "dense cloud cpu workers threads cores parallel concurrency speed faster performance"),
            SettingsSearchItem(
                key: .cloudBatchRows, stage: .cloud, title: "Rows per batch",
                concepts: "dense cloud batch rows buffers memory throughput performance"),
            SettingsSearchItem(
                key: .cloudNeighbours, stage: .cloud, title: "Neighbours to check",
                concepts:
                    "dense cloud neighbours neighbors views consistency validation support faster slow processing time"),
            SettingsSearchItem(
                key: .cloudMinimumSupport, stage: .cloud, title: "Minimum supporting neighbours",
                concepts: "dense cloud support views noise noisy floaters floating outliers thin surfaces"),
            SettingsSearchItem(
                key: .cloudDepthTolerance, stage: .cloud, title: "Relative depth tolerance",
                concepts: "dense cloud consistency agreement tolerance depth noise noisy floaters outliers"),
            SettingsSearchItem(
                key: .cloudReprojectionTolerancePixels, stage: .cloud, title: "Round-trip tolerance (depth-map px)",
                concepts: "dense cloud consistency reprojection round trip pixels noise noisy outliers alignment"),
            SettingsSearchItem(
                key: .cloudMinimumParallaxDegrees, stage: .cloud, title: "Minimum viewing-ray angle (°)",
                concepts: "dense cloud parallax ray angle triangulation baseline noise noisy accuracy"),
            SettingsSearchItem(
                key: .fusionVoxelSize, stage: .fusion, title: "Target voxel size",
                concepts:
                    "fusion voxel voxels spacing resolution centimetres centimeters automatic fine coarse detail sharper faster slow processing time disk"
            ),
            SettingsSearchItem(
                key: .fusionDetailMultiplier, stage: .fusion, title: "Fusion detail multiplier",
                concepts: "fusion automatic voxel resolution detail fine sharper quality faster slow processing time"),
            SettingsSearchItem(
                key: .fusionAllowCoarserResolution, stage: .fusion,
                title: "Allow coarser voxels if the budget is exceeded",
                concepts: "fusion coarse fallback adaptive resolution budget memory disk resources"),
            SettingsSearchItem(
                key: .fusionMemoryBudgetMb, stage: .fusion, title: "Fusion memory",
                concepts: "fusion memory ram limit budget allocation out of memory resources"),
            SettingsSearchItem(
                key: .fusionIslandMinimumSizePercent, stage: .fusion, title: "Minimum size (% of main region)",
                concepts: "islands cleanup trim small regions threshold percent"),
            SettingsSearchItem(
                key: .fusionIslandMode, stage: .fusion, title: "Region cleanup",
                concepts:
                    "fusion islands disconnected detached floating regions noise noisy floaters cleanup main hull largest off keep all trim small"
            ),
            SettingsSearchItem(
                key: .meshCompleteSurface, stage: .mesh, title: "Infer missing surfaces",
                concepts:
                    "mesh fill holes gaps missing surfaces complete completion watertight poisson reconstruction slow processing time"
            ),
            SettingsSearchItem(
                key: .meshCloseInteriorHoles, stage: .mesh, title: "Close interior holes",
                concepts: "mesh fill holes gaps main hull enclosed closure missing surface"),
            SettingsSearchItem(
                key: .meshMaximumHoleRadius, stage: .mesh, title: "Maximum hole radius (m)",
                concepts: "mesh hole fill size limit metres meters unlimited radius"),
            SettingsSearchItem(
                key: .meshCloseHull, stage: .mesh, title: "Keep measurement hull",
                concepts:
                    "mesh fill holes close hull watertight shell volume measurement back bottom slow processing time"),
            SettingsSearchItem(
                key: .optimiseVegetation, section: .sceneUnderstanding, title: "Optimise vegetation",
                concepts:
                    "mesh vegetation trees grass leaves foliage plants optimize segmentation simplify fill holes gaps canopy"
            ),
            SettingsSearchItem(
                key: .vegetationMeshToleranceMultiplier, section: .sceneUnderstanding,
                title: "Vegetation mesh tolerance multiplier",
                concepts: "mesh vegetation trees grass leaves foliage plants simplification tolerance detail"),
            SettingsSearchItem(
                key: .faceLimit, stage: .mesh, title: "Triangle budget",
                concepts:
                    "mesh triangles polygons faces geometry complexity simplify simplification decimation detail smaller model file size"
            ),
            SettingsSearchItem(
                key: .meshIslandMinimumAreaPercent, stage: .mesh, title: "Minimum area (% of main surface)",
                concepts: "islands cleanup trim small regions threshold percent"),
            SettingsSearchItem(
                key: .meshBoundaryTrim, stage: .mesh, title: "Boundary trimming",
                concepts: "crop edges conservative aggressive subject surroundings guide context terrain camera"
            ),
            SettingsSearchItem(
                key: .meshIslandMode, stage: .mesh, title: "Surface cleanup",
                concepts:
                    "mesh islands disconnected detached floating rocks regions noise noisy floaters cleanup main hull largest off keep all trim small"
            ),
            SettingsSearchItem(
                key: .texturePackingDivisor, stage: .texture, title: "Packing resolution",
                concepts:
                    "texture atlas packing grid full half quarter automatic islands uv memory faster slow processing time"
            ),
            SettingsSearchItem(
                key: .textureJointSolve, stage: .texture, title: "Joint island solving",
                concepts:
                    "texture uv charts islands larger bigger continuous fewer seams join joint solve boundaries unwrap quality processing time"
            ),
            SettingsSearchItem(
                key: .textureReuseIslands, stage: .texture, title: "Reuse similar islands",
                concepts:
                    "texture atlas deduplicate duplicate reuse islands colours colors patterns packing space rebake slow processing time"
            ),
            SettingsSearchItem(
                key: .textureReuseColourTolerance, stage: .texture, title: "Colour match tolerance",
                concepts: "texture reuse colour color similarity tolerance islands duplicates"),
            SettingsSearchItem(
                key: .textureReuseVariationTolerance, stage: .texture, title: "Detail tolerance",
                concepts: "texture reuse pattern detail variation similarity tolerance islands duplicates"),
            SettingsSearchItem(
                key: .textureCorrectLensFlare, stage: .texture, title: "Lens flare correction",
                concepts:
                    "texture glare sunlight lens flare haze bright wash washed out correction photo slow processing time"
            ),
            SettingsSearchItem(
                key: .texturePriority, stage: .texture, title: "Painted texture priorities",
                concepts: "texture priority priorities paint brush detail important areas rock resolution"),
            SettingsSearchItem(
                key: .vegetationTextureScale, section: .sceneUnderstanding, title: "Vegetation texture scale",
                concepts:
                    "texture vegetation trees grass leaves foliage plants scale budget resolution packing detail slow processing time"
            ),
            SettingsSearchItem(
                key: .textureSize, stage: .texture, title: "Atlas size (px)",
                concepts: "texture atlas resolution pixels sharp sharper blurry blur detail quality file size memory"),
            SettingsSearchItem(
                key: .textureChartFaces, stage: .texture, title: "Maximum triangles per UV chart",
                concepts: "texture uv chart faces triangles islands seams parameterization solve slow processing time"),
            SettingsSearchItem(
                key: .textureChartAngle, stage: .texture, title: "Maximum chart normal angle (°)",
                concepts: "texture uv chart normal angle seams distortion stretch"),
            SettingsSearchItem(
                key: .textureGutter, stage: .texture, title: "Island padding (px)",
                concepts: "texture atlas uv island padding gutter border bleeding gaps"),
            SettingsSearchItem(
                key: .textureJpegQuality, stage: .texture, title: "JPEG quality",
                concepts: "texture jpeg jpg compression quality artefacts artifacts file size smaller export"),
            SettingsSearchItem(
                key: .textureColourEnhancement, stage: .texture, title: "Colour finish",
                concepts:
                    "texture colour color finish enhancement vivid saturation contrast brightness midtones muted photographic"
            ),
            SettingsSearchItem(
                key: .textureSeamBlendPixels, stage: .texture, title: "Maximum seam softening (atlas px)",
                concepts: "texture seams blend blending soften softening smooth transitions colour color stitching"),
            SettingsSearchItem(
                key: .textureSuppressSky, section: .sceneUnderstanding, title: "Reduce sky colour bleed",
                concepts: "texture sky blue halo bleeding colour color edge foreground skyline"),
            SettingsSearchItem(
                key: .textureSkyMarginPixels, section: .sceneUnderstanding, title: "Skyline safety margin (source px)",
                concepts: "texture sky blue halo bleeding margin pixels edge foreground skyline"),
            SettingsSearchItem(
                key: .exportValidate, stage: .export, title: "Validate saved GLB",
                concepts: "export glb gltf file structural validation verify check corruption integrity"),
        ]
    }
}
