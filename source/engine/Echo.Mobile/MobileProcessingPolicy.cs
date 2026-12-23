using Echo.Models;

namespace Echo.Mobile;

public sealed class MobileProcessingPolicy
{
    public const int MaximumPhotos = 200;
    public const int MaximumDimension = 1920;
    public const int FeatureLimit = 1000;
    public const int PairWindow = 4;
    public const int MaximumSeconds = 300;
    public const int MaximumWorkers = 2;

    public void Validate(MobileAlignmentRequest request)
    {
        var options = request.Settings ?? throw new EchoException("Processing settings are required.", 2);
        var invalidImages = options.PhotoLimit is < 3 or > MaximumPhotos
            || options.ImageDimension is < 640 or > MaximumDimension || options.FeatureLimit is < 500 or > 4000;
        var invalidDepth = options.PairWindow is < 2 or > 12 || options.DepthWidth is < 160 or > 640
            || options.DepthPlanes is < 16 or > 96;
        var invalidSurface = options.FaceLimit is < 1000 or > 250000 || options.TextureSize is not (1024 or 2048)
            || options.FusionSamples is < 100000 or > 1000000;
        if (invalidImages || invalidDepth || invalidSurface || options.MaximumSeconds is < 60 or > 1800)
        {
            throw new EchoException("Processing settings exceed the supported phone limits.", 2);
        }

        var invalidWork = options.BundleIterations is < 1 or > 100 || options.DepthRefinementSamples is < 3 or > 16
            || options.DepthNeighbours is < 1 or > 8;
        if (invalidWork || options.FusionMemoryBudgetMb is < 64 or > 512)
        {
            throw new EchoException("Choose supported phone worker and memory budgets.", 2);
        }
        Settings(options).Validate();
        if (options.LocalReconstruction && request.Polygon != null)
        {
            throw new EchoException("A GPS processing polygon cannot be used in Local mode. Remove the polygon or choose Geographic mode.", 2);
        }
        GpsPolygonValidation.ValidateAll(request.Polygon == null ? [] : [request.Polygon]);
        var photos = request.Photos ?? throw new EchoException("Photographs are required.", 2);
        if (request.Target is not ("alignment" or "depth" or "cloud" or "fusion" or "mesh" or "texture" or "export" or "model"))
        {
            throw new EchoException("Choose alignment, depth, cloud, fusion, mesh, texture or a textured model.", 2);
        }
        var invalidRequest = request.Version != 1 || (photos.Count < 3 || photos.Count > options.PhotoLimit);
        if (invalidRequest)
        {
            throw new EchoException($"This run accepts 3–{options.PhotoLimit} photographs. Change the photo limit in processing settings.", 2);
        }

        if (photos.Select(photo => photo.Id).Distinct(StringComparer.Ordinal).Count() != photos.Count)
        {
            throw new EchoException("Each photograph must have a unique identifier.", 2);
        }

        if (!Path.IsPathFullyQualified(request.InputDirectory) || !Path.IsPathFullyQualified(request.OutputPath))
        {
            throw new EchoException("Phone preview paths must be absolute.", 2);
        }

        if (request.CacheDirectory != null && !Path.IsPathFullyQualified(request.CacheDirectory))
        {
            throw new EchoException("The processing cache path must be absolute.", 2);
        }

        foreach (var photo in request.Photos)
        {
            photo.Gps?.Validate();
            var invalidSize = photo.Width < 32 || photo.Width > options.ImageDimension || photo.Height < 32 || photo.Height > options.ImageDimension;
            var invalidFocal = !double.IsFinite(photo.FocalPixels) || photo.FocalPixels < 1 || photo.FocalPixels > 10000;
            var invalidId = photo.Id.Length != 64 || photo.Id.Any(character => !char.IsAsciiHexDigit(character));
            if (invalidSize || invalidFocal || invalidId)
            {
                throw new EchoException($"Phone inputs require a valid photo hash, calibration and dimensions up to {options.ImageDimension} pixels.", 2);
            }

            var path = Path.Combine(request.InputDirectory, photo.Id + ".gray");
            if (new FileInfo(path).Length != photo.Width * photo.Height)
            {
                throw new EchoException("A prepared photo is incomplete. Try the preview again.", 2);
            }
        }
    }

    public Settings Settings(MobileProcessingSettings options)
    {
        return new Settings
        {
            FeatureWidth = options.ImageDimension,
            FeatureLimit = options.FeatureLimit,
            PairWindow = options.PairWindow,
            GpsPairNeighbours = options.SmartLinking ? 4 : 0,
            FrustumPairNeighbours = options.SmartLinking ? 8 : 0,
            MatchAllPairs = options.MatchAllPairs,
            MatchRatioThreshold = options.MatchRatioThreshold,
            MatchDistanceThreshold = options.MatchDistanceThreshold,
            BundleIterations = options.BundleIterations,
            DepthWidth = options.DepthWidth,
            DepthPlanes = options.DepthPlanes,
            DepthRefinementSamples = options.DepthRefinementSamples,
            DepthNeighbours = options.DepthNeighbours,
            DepthRangeAutomatic = options.DepthRangeAutomatic,
            DepthNear = options.DepthNear,
            DepthFar = options.DepthFar,
            CloudNeighbours = options.CloudNeighbours,
            CloudMinimumSupport = options.CloudMinimumSupport,
            CloudDepthTolerance = options.CloudDepthTolerance,
            CloudReprojectionTolerancePixels = options.CloudReprojectionTolerancePixels,
            CloudMinimumParallaxDegrees = options.CloudMinimumParallaxDegrees,
            FusionMemoryBudgetMb = options.FusionMemoryBudgetMb,
            FusionDetailMultiplier = options.FusionDetailMultiplier,
            FusionVoxelSize = options.FusionVoxelSize,
            FusionAllowCoarserResolution = options.FusionAllowCoarserResolution,
            FaceLimit = options.FaceLimit,
            TextureSize = options.TextureSize,
            TextureJointSolve = true,
            TexturePackingDivisor = 2,
            TextureReuseIslands = true,
            TextureJpegQuality = options.TextureJpegQuality,
            TextureSeamBlendPixels = options.TextureSeamBlendPixels,
            TextureColourEnhancement = options.TextureColourEnhancement,
            TextureChartFaces = options.TextureChartFaces,
            TextureChartAngle = options.TextureChartAngle,
            TextureGutter = options.TextureGutter,
            DetectLines = false,
            ScaleInvariantFeatures = true,
            GuidedAlignmentPass = false,
            ComputeBackend = ComputeBackend.Auto,
            DepthConcurrency = 1,
            DepthWorkerThreads = MaximumWorkers,
            CloudWorkerThreads = MaximumWorkers,
            DepthSuppressSky = false,
            OptimiseVegetation = false,
            MeshBoundaryTrim = options.MeshBoundaryTrim,
            MeshCompleteSurface = options.MeshCompleteSurface,
            MeshCloseHull = false,
            TextureSuppressSky = false
        };
    }
}
