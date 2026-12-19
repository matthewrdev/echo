using System.Security.Cryptography;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Previews;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Handoff;

public sealed class HandoffReviews : IHandoffReviews
{
    public const long MaximumModelBytes = 100L * 1024 * 1024;
    private readonly IReconstructionReviewBuilder builder;
    private readonly IProjectStoreFactory stores;
    private readonly IStagePreviewArtifacts previews;
    private readonly IHandoffVertexReader vertices;
    private readonly IJsonCodec json;

    public HandoffReviews(IProjectStoreFactory stores, IStagePreviewArtifacts previews, IReconstructionReviewBuilder builder,
        IHandoffVertexReader vertices, IJsonCodec json)
    {
        this.vertices = vertices;
        this.json = json;
        this.builder = builder;
        this.stores = stores;
        this.previews = previews;
    }

    public IReadOnlyList<HandoffRun> Runs(string project, string projectId)
    {
        var store = Open(project, projectId);
        return store.ListRuns().Where(run => run.Status == "completed")
            .OrderByDescending(run => run.Created).Take(100)
            .Select(run => new HandoffRun { Id = run.Id, Target = run.Target, Created = run.Created }).ToArray();
    }

    public HandoffReview Preview(string project, string projectId, string runId, CancellationToken cancellation)
    {
        if (!Guid.TryParseExact(runId, "N", out _))
        {
            throw new EchoException("Invalid active run.", 6);
        }

        var store = Open(project, projectId);
        // The worker owns the run lease. Only follow artifact references from its atomic run manifest.
        var manifest = Contained(store, store.PathFor($"runs/{runId}/run.json"));
        if (new FileInfo(manifest).Length > 1024 * 1024)
        {
            throw new EchoException("Run metadata exceeds the preview limit.", 6);
        }

        var run = json.Read<StoredRunState>(manifest);
        if (run.Id != runId || run.Status != "running")
        {
            throw new EchoException("The requested run is no longer processing.", 6);
        }

        var review = new HandoffReview { ProjectId = projectId, RunId = run.Id, Status = run.Status, Frame = "model-local" };
        foreach (var stage in new[] { "mesh", "cloud", "alignment" })
        {
            if (!run.Artifacts.TryGetValue(stage, out var folder))
            {
                continue;
            }

            var file = stage == "alignment" ? "points.ply" : stage + ".ply";
            var path = Contained(store, store.PathFor(folder + "/" + file));
            review.Points = vertices.Read(path, stage, cancellation);
            if (review.Points.Count > 0)
            {
                review.CompletedStages.Add(stage);
                break;
            }
        }

        return review;
    }

    public HandoffReview Review(string project, string projectId, string runId)
    {
        var store = Open(project, projectId);
        using var lease = store.Lock("run");
        var run = Run(store, runId);
        var hasAlignment = run.Artifacts.ContainsKey("alignment") || run.Artifacts.ContainsKey("alignmentPreview");
        if (hasAlignment)
        {
            var relative = run.Artifacts.TryGetValue("alignment", out var folder)
                ? folder + "/scene.json"
                : run.Artifacts["alignmentPreview"] + "/preview.bin";
            Contained(store, store.PathFor(relative));
        }
        var scene = hasAlignment ? previews.Alignment(store, run) : new ReconstructionScene();
        if (scene.Cameras.Count > ReconstructionReviewBuilder.MaximumCameras || run.Snapshot.Images.Count > ReconstructionReviewBuilder.MaximumPhotos)
        {
            throw new EchoException("This run is too large for mobile review. Use a smaller capture set.", 2);
        }

        var result = builder.Build(store, run, scene, path => Contained(store, path));
        result.ProjectId = projectId;
        if (run.Artifacts.ContainsKey("export"))
        {
            var path = Contained(store, previews.ExportPath(store, run));
            result.ModelBytes = new FileInfo(path).Length;
            if (result.ModelBytes <= MaximumModelBytes)
            {
                using var input = File.OpenRead(path);
                result.ModelSha256 = Convert.ToHexStringLower(SHA256.HashData(input));
            }
        }

        return result;
    }

    public string Model(string project, string projectId, string runId)
    {
        var store = Open(project, projectId);
        var path = Contained(store, previews.ExportPath(store, Run(store, runId)));
        if (new FileInfo(path).Length > MaximumModelBytes)
        {
            throw new EchoException("This model exceeds the 100 MB mobile limit. Export a smaller model on the Mac.", 2);
        }

        return path;
    }

    public byte[] Thumbnail(string project, string projectId, string runId, string imageId)
    {
        var store = Open(project, projectId);
        var photo = Run(store, runId).Snapshot.Images.FirstOrDefault(image => image.Id == imageId)
            ?? throw new EchoException("This photograph is not part of the selected run.", 2);
        var path = Contained(store, store.PathFor(photo.Preview));
        using var source = SKBitmap.Decode(path) ?? throw new EchoException("Photo preview is unavailable.", 2);
        var scale = Math.Min(1, 640.0 / Math.Max(source.Width, source.Height));
        using var resized = source.Resize(new SKImageInfo(Math.Max(1, (int)(source.Width * scale)),
            Math.Max(1, (int)(source.Height * scale))), SKSamplingOptions.Default)
            ?? throw new EchoException("Could not read the photo preview.", 2);
        using var encoded = resized.Encode(SKEncodedImageFormat.Jpeg, 80);
        return encoded.ToArray();
    }

    private IProjectStore Open(string project, string projectId)
    {
        var store = stores.Open(project);
        if (store.Load().Id != projectId)
        {
            throw new EchoException("The desktop project changed. Pair again.", 6);
        }

        return store;
    }

    private RunData Run(IProjectStore store, string id)
    {
        var valid = Guid.TryParseExact(id, "N", out _);
        if (!valid || !store.ListRuns().Any(run => run.Id == id && run.Status == "completed"))
        {
            throw new EchoException("Choose a completed run from this project.", 2);
        }

        return store.GetRun(id);
    }

    private string Contained(IProjectStore store, string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(store.Root) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.Ordinal))
        {
            throw new EchoException("The saved artifact is outside the paired project.", 2);
        }

        var relative = Path.GetRelativePath(store.Root, full);
        var current = store.Root;
        foreach (var component in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, component);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new EchoException("Linked artifacts cannot be downloaded. Use artifacts stored inside the project.", 2);
            }
        }

        return full;
    }
}
