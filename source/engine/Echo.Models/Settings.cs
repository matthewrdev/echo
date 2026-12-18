namespace Echo.Models;

public sealed class Settings : System.Text.Json.Serialization.IJsonOnDeserializing
{
    public const double MinimumFusionVoxelSize = .025;

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<GpsPolygon>? GpsPolygons
    {
        get; set;
    }

    public List<ExclusionRegion> ExclusionRegions { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ColourGrade? ColourGrade
    {
        get; set;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool TextureCorrectLensFlare
    {
        get; set;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TextureRestorationPainting? TextureRestoration
    {
        get; set;
    }

    public TexturePriorityPainting? TexturePriority
    {
        get; set;
    }

    private ProcessingKind? processingKind;
    private int? lodDepth;
    private int? lodTextureSize;

    public ProcessingKind ProcessingKind
    {
        get => processingKind ?? ProcessingKind.Model;
        set => processingKind = value;
    }

    public int LodDepth
    {
        get => lodDepth ?? 2;
        set => lodDepth = value;
    }

    public int LodTextureSize
    {
        get => lodTextureSize ?? 2048;
        set => lodTextureSize = value;
    }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? LodTriangleBudgets
    {
        get; set;
    }

    // Read the earlier export-only settings without writing them into new configurations.
    [System.Text.Json.Serialization.JsonPropertyName("exportLod")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyExportLod
    {
        get => null;
        set => processingKind ??= value.HasValue ? value.Value ? ProcessingKind.Lod : ProcessingKind.Model : null;
    }

    [System.Text.Json.Serialization.JsonPropertyName("exportLodDepth")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyExportLodDepth
    {
        get => null;
        set => lodDepth ??= value;
    }

    [System.Text.Json.Serialization.JsonPropertyName("exportLodTextureSize")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyExportLodTextureSize
    {
        get => null;
        set => lodTextureSize ??= value;
    }

    public ProcessingMemoryMode ProcessingMemoryMode { get; set; } = ProcessingMemoryMode.Paged;
    public int ProcessingMemoryBudgetMb { get; set; } = 0;
    public int ProcessingDiskBudgetMb { get; set; } = 0;
    public bool OptimiseVegetation { get; set; } = false;
    public double VegetationMeshToleranceMultiplier { get; set; } = 2.5;
    public double VegetationTextureScale { get; set; } = .25;
    public bool RecoverCliffDepth { get; set; } = false;
    public bool DepthSuppressSky { get; set; } = true;

    /// <summary>
    /// Photo segmentation scale as a 1:N ratio of each photograph: 1 full, 2 half, 4 quarter.
    /// 0 keeps the legacy fixed 1,280 px long edge used before the ratio existed.
    /// </summary>
    public int SemanticResolutionDivisor { get; set; } = 2;

    // Full is zero and must be written explicitly. Omitted modes use Lightweight.
    public SemanticMode SemanticMode { get; set; } = SemanticMode.Lightweight;

    // Apply to the run snapshot only. The project retains the user's individual switches.
    public void ApplySemanticMode()
    {
        if (SemanticMode == SemanticMode.Off)
        {
            ExcludeVegetationFromMatching = false;
            DepthSuppressSky = false;
            TextureSuppressSky = false;
            RecoverCliffDepth = false;
            OptimiseVegetation = false;
        }
    }

    public bool ScaleInvariantFeatures { get; set; } = true;
    public bool GuidedAlignmentPass { get; set; } = true;
    public bool DetectLines { get; set; } = true;
    public int LineLimit { get; set; } = 500;
    public int LineMinimumLength { get; set; } = 24;
    public double LineGradientThreshold { get; set; } = .015;
    public bool LineSplitRegions { get; set; } = true;
    public int FeatureWidth { get; set; } = 2560;
    public int BundleIterations { get; set; } = 50;
    public int FeatureLimit { get; set; } = 8000;
    public int PairWindow { get; set; } = 5;
    public bool MatchAllPairs
    {
        get; set;
    }
    public int GpsPairNeighbours { get; set; } = 12;
    public int FrustumPairNeighbours { get; set; } = 32;
    // Zero selects an automatic distance; positive values retain a custom distance.
    public double PairSearchDistance
    {
        get; set;
    }
    public double MatchRatioThreshold { get; set; } = .72;
    public double MatchDistanceThreshold { get; set; } = .65;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExcludeVegetationFromMatching
    {
        get; set;
    }
    public int CloudWorkerThreads { get; set; } = 0;
    public int CloudBatchRows { get; set; } = 8;
    public int CloudNeighbours { get; set; } = 16;
    public int CloudMinimumSupport { get; set; } = 2;
    public double CloudDepthTolerance { get; set; } = .01;
    public double CloudReprojectionTolerancePixels { get; set; } = 1.5;
    public double CloudMinimumParallaxDegrees { get; set; } = .5;
    public double FusionDetailMultiplier { get; set; } = 1;
    public int FusionMemoryBudgetMb { get; set; } = 0;
    public double FusionVoxelSize { get; set; } = 0;
    public bool FusionAllowCoarserResolution { get; set; } = false;
    public IslandTrimMode FusionIslandMode { get; set; } = IslandTrimMode.Main;
    public double FusionIslandMinimumSizePercent { get; set; } = .1;
    public bool TextureSuppressSky { get; set; } = true;
    public int TextureSkyMarginPixels { get; set; } = 8;
    public int TextureSeamBlendPixels { get; set; } = 4;
    public double TextureColourEnhancement { get; set; } = .5;
    public int TextureJpegQuality { get; set; } = 92;
    public int TextureChartFaces { get; set; } = 512;
    public double TextureChartAngle { get; set; } = 60;
    public int TextureGutter { get; set; } = 4;
    public int TexturePackingDivisor { get; set; } = 0;
    public bool TextureJointSolve { get; set; } = false;
    public bool TextureReuseIslands { get; set; } = false;
    public int TextureReuseColourTolerance { get; set; } = 3;
    public int TextureReuseVariationTolerance { get; set; } = 6;
    public bool ExportValidate { get; set; } = true;
    public int DepthConcurrency { get; set; } = 0;
    public ComputeBackend ComputeBackend { get; set; } = ComputeBackend.Auto;
    public string DepthBackend { get; set; } = "auto";
    public int DepthWorkerThreads { get; set; } = 0;
    public int DepthMemoryBudgetMb { get; set; } = 0;
    public int DepthWidth { get; set; } = 2560;
    public int DepthPlanes { get; set; } = 128;
    public int DepthRefinementSamples { get; set; } = 13;
    public int DepthNeighbours { get; set; } = 4;
    public bool DepthRangeAutomatic { get; set; } = true;
    public double DepthNear { get; set; } = 2;
    public double DepthFar { get; set; } = 100;
    public SubjectDistanceMode SubjectDistanceMode { get; set; } = SubjectDistanceMode.Auto;
    public double SubjectDistanceLimit { get; set; } = 200;
    public int TextureSize { get; set; } = 4096;
    public int FaceLimit { get; set; } = 500000;
    public bool MeshCompleteSurface { get; set; } = true;
    public bool MeshCloseInteriorHoles { get; set; } = true;
    public double MeshMaximumHoleRadius { get; set; } = 0;
    public bool MeshCloseHull { get; set; } = false;
    public IslandTrimMode MeshIslandMode { get; set; } = IslandTrimMode.Main;
    public double MeshIslandMinimumAreaPercent { get; set; } = .1;

    void System.Text.Json.Serialization.IJsonOnDeserializing.OnDeserializing()
    {
        // Missing fields in saved JSON retain their historical meanings.
        OptimiseVegetation = true;
        FeatureWidth = 2000;
        FeatureLimit = 6000;
        DepthWidth = 2048;
        DepthPlanes = 96;
        DepthRefinementSamples = 9;
        DepthNeighbours = 3;
        FusionDetailMultiplier = 1;
        TexturePackingDivisor = 2;
        TextureReuseIslands = true;
        TextureSize = 8192;
        FaceLimit = 2000000;
        TextureJointSolve = false;
        VegetationTextureScale = 1;
        SemanticResolutionDivisor = 0;
    }

    public void Validate()
    {
        if (!double.IsFinite(MeshMaximumHoleRadius) || MeshMaximumHoleRadius < 0)
        {
            throw new EchoException("Maximum hole radius must be nonnegative metres; use 0 for unlimited.", 2);
        }

        if (!Enum.IsDefined(ProcessingKind))
        {
            throw new EchoException("Unknown processing kind. Choose model or lod.", 2);
        }

        if (LodDepth is < 1 or > 4 || LodTextureSize is not (1024 or 2048 or 4096))
        {
            throw new EchoException("LOD depth must be 1–4 and tile texture size must be 1024, 2048 or 4096.", 2);
        }

        if (ProcessingKind == ProcessingKind.Lod)
        {
            _ = Echo.Models.LodTriangleBudgets.Resolve(LodDepth, FaceLimit, LodTriangleBudgets);
        }

        ColourGrade?.Validate();
        TexturePriority?.Validate();
        TextureRestoration?.Validate();
        GpsPolygonValidation.ValidateAll(GpsPolygons ?? []);
        if (ExclusionRegions == null || ExclusionRegions.Any(region => region == null))
        {
            throw new EchoException("Exclusion regions must be an array of regions.", 2);
        }

        foreach (var region in ExclusionRegions)
        {
            region.Validate();
        }

        if (ExclusionRegions.Select(region => region.Id).Distinct(StringComparer.Ordinal).Count() != ExclusionRegions.Count)
        {
            throw new EchoException("Exclusion region IDs must be unique.", 2);
        }

        var invalidProcessing = !Enum.IsDefined(ProcessingMemoryMode)
            || ProcessingMemoryBudgetMb != 0 && ProcessingMemoryBudgetMb is < 256 or > 524287
            || ProcessingDiskBudgetMb < 0;
        var invalidLines = LineLimit is < 1 or > 5000 || LineMinimumLength is < 8 or > 1000;
        var invalidLineThreshold = !double.IsFinite(LineGradientThreshold) || LineGradientThreshold is < .001 or > .2;
        var invalidAlignmentSettings = BundleIterations is < 1 or > 500
            || FeatureWidth is < 64 or > 8192
            || FeatureLimit is < 32 or > 20000
            || PairWindow is < 1 or > 100;
        var invalidMatchingSettings = GpsPairNeighbours is < 0 or > 100
            || !double.IsFinite(MatchRatioThreshold)
            || MatchRatioThreshold <= 0 || MatchRatioThreshold > 1
            || !double.IsFinite(MatchDistanceThreshold)
            || MatchDistanceThreshold <= 0 || MatchDistanceThreshold > 4;
        var invalidPairSelection = FrustumPairNeighbours is < 0 or > 100
            || !double.IsFinite(PairSearchDistance)
            || PairSearchDistance != 0 && PairSearchDistance is < 1 or > 5000;
        var invalidCloudExecution = CloudWorkerThreads is < 0 or > 256 || CloudBatchRows is < 1 or > 128;
        var invalidCloudSettings = CloudNeighbours is < 1 or > 64
            || CloudMinimumSupport < 1 || CloudMinimumSupport > CloudNeighbours
            || !double.IsFinite(CloudDepthTolerance)
            || CloudDepthTolerance < .001 || CloudDepthTolerance > .1;
        var invalidCloudGeometry = !double.IsFinite(CloudReprojectionTolerancePixels)
            || CloudReprojectionTolerancePixels is < .1 or > 10
            || !double.IsFinite(CloudMinimumParallaxDegrees)
            || CloudMinimumParallaxDegrees is < 0 or > 10;
        var invalidFusionSettings = !double.IsFinite(FusionDetailMultiplier)
            || FusionDetailMultiplier < .25 || FusionDetailMultiplier > 16;
        var invalidFusionMemory = FusionMemoryBudgetMb != 0 && FusionMemoryBudgetMb is < 64 or > 524287;
        var invalidFusionResolution = !double.IsFinite(FusionVoxelSize)
            || FusionVoxelSize != 0 && FusionVoxelSize < MinimumFusionVoxelSize;
        if (invalidFusionResolution)
        {
            throw new EchoException("Fusion target voxel size must be Auto (0) or at least 2.5 cm (0.025 m).", 2);
        }

        var invalidFusionIslands = !Enum.IsDefined(FusionIslandMode)
            || !double.IsFinite(FusionIslandMinimumSizePercent)
            || FusionIslandMinimumSizePercent is < 0 or > 100;
        var invalidDepthMemory = DepthMemoryBudgetMb != 0 && DepthMemoryBudgetMb is < 256 or > 524287;
        var invalidDepthExecution = DepthConcurrency is < 0 or > 16
            || DepthWorkerThreads is < 0 or > 256
            || invalidDepthMemory
            || !Enum.IsDefined(ComputeBackend)
            || DepthBackend is not ("auto" or "cpu" or "metal" or "metal-validated");
        var invalidDepthResolution = DepthWidth is < 32 or > 8192
            || DepthPlanes is < 8 or > 2048
            || DepthRefinementSamples is < 3 or > 128
            || DepthNeighbours is < 1 or > 32;
        var invalidDepthRange = !double.IsFinite(DepthNear)
            || !double.IsFinite(DepthFar)
            || DepthNear <= 0
            || DepthFar <= DepthNear;
        var invalidSubjectDistance = !Enum.IsDefined(SubjectDistanceMode)
            || !double.IsFinite(SubjectDistanceLimit) || SubjectDistanceLimit <= 0;
        var invalidOutputSettings = TextureSize is < 256 or > 8192
            || (TextureSize & (TextureSize - 1)) != 0
            || FaceLimit is < 1 or > 10000000
            || TextureSeamBlendPixels is < 0 or > 16
            || !double.IsFinite(TextureColourEnhancement)
            || TextureColourEnhancement is < 0 or > 1
            || TextureJpegQuality is < 25 or > 100
            || TextureChartFaces is < 16 or > 8192
            || TextureGutter is < 1 or > 16
            || TexturePackingDivisor is not (0 or 1 or 2 or 4)
            || TextureReuseColourTolerance is < 0 or > 32
            || TextureReuseVariationTolerance is < 0 or > 64
            || TextureSkyMarginPixels is < 1 or > 64
            || !double.IsFinite(TextureChartAngle)
            || TextureChartAngle is < 10 or > 80;
        var invalidIslandSettings = !Enum.IsDefined(MeshIslandMode)
            || !double.IsFinite(MeshIslandMinimumAreaPercent)
            || MeshIslandMinimumAreaPercent is < 0 or > 100;
        var invalidSemanticSettings = !double.IsFinite(VegetationMeshToleranceMultiplier)
            || VegetationMeshToleranceMultiplier is < 1 or > 4
            || !double.IsFinite(VegetationTextureScale)
            || VegetationTextureScale is < .25 or > 1
            || !Enum.IsDefined(SemanticMode)
            || SemanticResolutionDivisor is not (0 or 1 or 2 or 4);
        var invalidSettings = invalidProcessing || invalidSemanticSettings || invalidAlignmentSettings
            || invalidLines
            || invalidLineThreshold
            || invalidMatchingSettings
            || invalidPairSelection
            || invalidCloudExecution
            || invalidCloudSettings
            || invalidCloudGeometry
            || invalidFusionSettings
            || invalidFusionMemory
            || invalidFusionIslands
            || invalidDepthExecution
            || invalidDepthResolution
            || invalidDepthRange
            || invalidSubjectDistance
            || invalidOutputSettings
            || invalidIslandSettings;

        if (invalidSettings)
        {
            throw new EchoException("Invalid settings. Check documented image, depth, texture and face limits.", 2);
        }
    }
}
