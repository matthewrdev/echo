namespace Echo.Mobile;

public sealed class MobileProcessingSettings
{
    public Echo.Models.BoundaryTrimMode MeshBoundaryTrim { get; set; } = Echo.Models.BoundaryTrimMode.Off;
    public bool MeshCompleteSurface { get; set; } = true;
    public bool LocalReconstruction
    {
        get; set;
    }
    public int PhotoLimit { get; set; } = 40;
    public int ImageDimension { get; set; } = 960;
    public int FeatureLimit { get; set; } = 1000;
    public int PairWindow { get; set; } = 4;
    public bool SmartLinking { get; set; } = true;
    public bool MatchAllPairs { get; set; } = false;
    public double MatchRatioThreshold { get; set; } = 0.72;
    public double MatchDistanceThreshold { get; set; } = 0.65;
    public int BundleIterations { get; set; } = 12;
    public int DepthWidth { get; set; } = 320;
    public int DepthPlanes { get; set; } = 32;
    public int DepthRefinementSamples { get; set; } = 3;
    public int DepthNeighbours { get; set; } = 2;
    public bool DepthRangeAutomatic { get; set; } = true;
    public double DepthNear { get; set; } = 2.0;
    public double DepthFar { get; set; } = 100.0;
    public int CloudNeighbours { get; set; } = 16;
    public int CloudMinimumSupport { get; set; } = 2;
    public double CloudDepthTolerance { get; set; } = 0.01;
    public double CloudReprojectionTolerancePixels { get; set; } = 1.5;
    public double CloudMinimumParallaxDegrees { get; set; } = 0.5;
    public int FusionSamples { get; set; } = 200000;
    public int FusionMemoryBudgetMb { get; set; } = 128;
    public double FusionDetailMultiplier { get; set; } = 1.0;
    public double FusionVoxelSize { get; set; } = 0.0;
    public bool FusionAllowCoarserResolution { get; set; } = true;
    public int FaceLimit { get; set; } = 25000;
    public int TextureSize { get; set; } = 1024;
    public int TextureJpegQuality { get; set; } = 92;
    public int TextureSeamBlendPixels { get; set; } = 4;
    public double TextureColourEnhancement { get; set; } = 0.0;
    public int TextureChartFaces { get; set; } = 512;
    public double TextureChartAngle { get; set; } = 60.0;
    public int TextureGutter { get; set; } = 4;
    public int MaximumSeconds { get; set; } = 300;
}
