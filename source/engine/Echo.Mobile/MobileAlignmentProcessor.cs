using Echo.Features;
using Echo.Telemetry;
using Echo.Geometry;
using Echo.Matching;
using Echo.Models;
using Echo.Reconstruction;
using Echo.Compute;

namespace Echo.Mobile;

public sealed class MobileAlignmentProcessor : IMobileProcessor
{
    private readonly MobileProcessingPolicy policy;
    private readonly IImagePairSelector selector;
    private readonly IPerformanceTrace trace;
    private readonly IFeatureMatcher matcher;
    private readonly MobileIncrementalAlignment alignment;
    private readonly IMobileProcessingCache cache;
    private readonly MobileStageWriter stages;
    private readonly MobileStageRunner timing;
    private readonly IComputeService? compute;

    public MobileAlignmentProcessor(MobileProcessingPolicy policy, IImagePairSelector selector, IPerformanceTrace trace,
        IFeatureMatcher matcher, MobileIncrementalAlignment alignment, IMobileProcessingCache cache, MobileStageWriter stages, MobileStageRunner timing, IComputeService? compute = null)
    {
        this.policy = policy;
        this.selector = selector;
        this.trace = trace;
        this.matcher = matcher;
        this.alignment = alignment;
        this.cache = cache;
        this.stages = stages;
        this.timing = timing;
        this.compute = compute;
    }

    public MobilePreview Process(MobileAlignmentRequest request, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        return Align(request, progress, cancellation).Preview;
    }

    public MobileAlignedCapture Align(MobileAlignmentRequest request, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        policy.Validate(request);
        cancellation.ThrowIfCancellationRequested();
        var settings = policy.Settings(request.Settings);
        settings.GpsPolygons = request.Polygon == null ? [] : [request.Polygon];
        var reuse = new MobileReuseReport();
        var featureKeys = request.Photos.ToDictionary(photo => photo.Id, photo => cache.FeatureKey(request, photo));
        var features = timing.Run("features", () =>
        {
            var result = Extract(request, featureKeys, reuse, progress, cancellation);
            stages.Features(request.InputDirectory, result, cancellation);
            return result;
        });
        var project = new ProjectData
        {
            Id = "mobile-" + request.CaptureId,
            Name = request.Name,
            Settings = settings,
            Images = request.Photos.Select(photo => new Photo
            {
                Id = photo.Id,
                Name = photo.Name,
                Source = photo.Id + ".jpg",
                Hash = photo.Id,
                Width = photo.Width,
                Height = photo.Height,
                FocalPixels = photo.FocalPixels,
                Attitude = photo.Attitude,
                Gps = photo.Gps,
                FocalSource = "mobile EXIF or field-of-view estimate",
                Camera = "mobile"
            }).ToList()
        };
        var pairs = timing.Run("matching", () =>
        {
            var result = Match(request, project, features, featureKeys, reuse, progress, cancellation);
            stages.Matches(request.InputDirectory, result, cancellation);
            return result;
        });
        // Positioning controls the reconstruction frame independently of pair selection.
        if (request.Settings.LocalReconstruction)
        {
            foreach (var image in project.Images)
            {
                image.Gps = null;
                image.Attitude = null;
            }
        }

        progress(new MobileJobStatus("running", "Aligning cameras and sparse points", Stage: "alignment"));
        var capture = timing.Run("alignment", () => AlignCapture(request, project, pairs, featureKeys, reuse, progress, cancellation));
        if (capture.Preview.Quality != null)
        {
            var counts = features.ToDictionary(set => set.ImageId, set => set.Features.Count);
            foreach (var photo in capture.Preview.Quality.Photos)
            {
                photo.DetectedFeatures = counts.GetValueOrDefault(photo.Id);
            }
            capture.Preview.Quality.SettingsJson = System.Text.Json.JsonSerializer.Serialize(request.Settings, MobileJsonContext.Default.MobileProcessingSettings);
        }
        return capture;
    }

    private MobileAlignedCapture AlignCapture(MobileAlignmentRequest request, ProjectData project, List<ImagePair> pairs,
        IReadOnlyDictionary<string, string> featureKeys, MobileReuseReport reuse, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        var scene = alignment.Align(request, project, pairs, featureKeys, reuse, progress, cancellation);
        cancellation.ThrowIfCancellationRequested();
        if (scene.Cameras.Count < 3 || scene.Points.Count == 0)
        {
            throw new EchoException("Not enough overlap for a sparse preview. Add more angles or process this capture on the Mac.", 2);
        }

        stages.Matches(request.InputDirectory, pairs, cancellation);
        var preview = Preview(project, scene);
        preview.Reuse = reuse;
        if (request.Settings.LocalReconstruction)
        {
            preview.Warnings.Add("Local reconstruction: GPS does not set position or scale. Distances are in arbitrary units.");
        }
        else if (scene.Origin == null)
        {
            preview.Warnings.Add("GPS could not establish scale. Distances are in model units.");
        }

        if (scene.Cameras.Count < project.Images.Count)
        {
            preview.Warnings.Add($"Incomplete alignment: {scene.Cameras.Count} of {project.Images.Count} photos registered. Unregistered photos do not contribute to the model.");
        }
        preview.ProcessingSettings = request.Settings;
        preview.Georeferenced = scene.Origin != null;
        if (request.Polygon != null && scene.Origin == null)
        {
            throw new EchoException("The processing polygon needs a GPS-referenced reconstruction. Select at least three photos with reliable GPS or remove the polygon.", 2);
        }
        return new MobileAlignedCapture(project, scene, preview);
    }

    private List<FeatureSet> Extract(MobileAlignmentRequest request, IReadOnlyDictionary<string, string> keys, MobileReuseReport reuse, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        var sets = new List<FeatureSet>(request.Photos.Count);
        foreach (var photo in request.Photos)
        {
            cancellation.ThrowIfCancellationRequested();
            progress(new MobileJobStatus("running", "Detecting image features", sets.Count, request.Photos.Count, "features", "photos"));
            var cached = cache.Read<FeatureSet>(request, keys[photo.Id]);
            if (cached != null)
            {
                reuse.FeaturePhotos++;
                sets.Add(cached);
                progress(new MobileJobStatus("running", "Reused saved image features", sets.Count, request.Photos.Count, "features", "photos"));
                continue;
            }
            var bytes = File.ReadAllBytes(Path.Combine(request.InputDirectory, photo.Id + ".gray"));
            var pixels = new float[bytes.Length];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = bytes[index] / 255f;
            }

            sets.Add(new FeatureSet
            {
                ImageId = photo.Id,
                Features = ScaleSpaceFeatures.Detect(pixels, photo.Width, photo.Height,
                    request.Settings.FeatureLimit, cancellation, compute: compute, backend: ComputeBackend.Auto)
            });
            cache.Write(request, keys[photo.Id], sets[^1], cancellation);
        }

        return sets;
    }

    private List<ImagePair> Match(MobileAlignmentRequest request, ProjectData project, List<FeatureSet> features,
        IReadOnlyDictionary<string, string> keys, MobileReuseReport reuse, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        var settings = project.Settings;
        var wanted = selector.Select(project, project.Images, keys);
        var positions = new Dictionary<string, int>();
        for (var index = 0; index < features.Count; index++)
        {
            positions.Add(features[index].ImageId, index);
        }

        var pairs = new List<ImagePair>();
        for (var index = 0; index < wanted.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var link = wanted[index];
            // Keep descriptor direction and pair cache keys in capture order.
            var first = Math.Min(positions[link.A], positions[link.B]);
            var second = Math.Max(positions[link.A], positions[link.B]);
            progress(new MobileJobStatus("running", "Matching photographs", index, wanted.Count, "matching", "pairs"));
            var key = MobileCacheFingerprint.Pair(keys[features[first].ImageId], keys[features[second].ImageId], request.Settings);
            var pair = cache.Read<ImagePair>(request, key);
            var cached = pair != null;
            if (pair == null)
            {
                pair = matcher.Match(features[first], features[second], settings, cancellation);
            }
            else
            {
                reuse.MatchedPairs++;
            }

            link.Matches = pair.Matches.Count;
            if (link.Matches >= 20)
            {
                ImagePairVerifier.Verify(project.Images[first], project.Images[second], pair, cancellation, compute, settings.ComputeBackend);
                link.Inliers = pair.Verification?.InlierCount;
                pairs.Add(pair);
            }

            if (!cached)
            {
                cache.Write(request, key, pair, cancellation);
            }
        }

        trace.PhotoLinking(new PhotoLinkingTrace(settings, project.Images, wanted));
        return pairs;
    }

    private MobilePreview Preview(ProjectData project, ReconstructionScene scene)
    {
        var placed = scene.Cameras.Select(camera => camera.ImageId).ToHashSet(StringComparer.Ordinal);
        var result = new MobilePreview
        {
            Quality = Echo.Projects.ReconstructionQualityAnalyzer.Analyze(project, scene),
            ProjectId = project.Id,
            ProjectName = project.Name + " · on-device",
            RunId = Guid.NewGuid().ToString("N"),
            Frame = scene.Frame,
            Origin = scene.Origin,
            Cameras = scene.Cameras,
            Photos = project.Images.Select(photo => new MobilePreviewPhoto
            {
                Id = photo.Id,
                Name = photo.Name,
                Hash = photo.Hash,
                Placed = placed.Contains(photo.Id)
            }).ToList(),
            Warnings = ["On-device processing used reduced images and estimated camera calibration.", .. scene.Warnings]
        };
        result.PointPhotos = [];
        var count = Math.Min(20000, scene.Points.Count);
        for (var index = 0; index < count; index++)
        {
            var point = scene.Points[(int)((long)index * scene.Points.Count / count)];
            result.Points.Add(point.Position);
            result.PointPhotos.Add(new[] { point.ImageA, point.ImageB }.Where(placed.Contains).Distinct().ToArray());
        }

        return result;
    }
}
