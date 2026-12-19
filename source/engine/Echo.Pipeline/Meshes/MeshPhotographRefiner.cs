using System.Text.Json.Nodes;
using Echo.Imaging;
using Echo.Infrastructure;
using Echo.Meshing;
using Echo.Meshing.Photographs;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Pipeline.Exporting;
using Echo.Pipeline.Features;
using Echo.Pipeline.Runs;
using Echo.Projects;

namespace Echo.Pipeline.Meshes;

public sealed class MeshPhotographRefiner : IMeshPhotographRefiner
{
    private readonly IPhotographSharpnessSource sharpness;
    private readonly IMeshBuilder meshes;
    private readonly IFileOperations files;
    private readonly IJsonCodec json;
    private readonly IPlyWriter ply;
    private readonly IImageWorkPlanner workPlanner;
    private readonly IOrderedWorkExecutor workExecutor;

    public MeshPhotographRefiner(IPhotographSharpnessSource sharpness, IMeshBuilder meshes,
        IFileOperations files, IJsonCodec json, IPlyWriter ply, IImageWorkPlanner workPlanner, IOrderedWorkExecutor workExecutor)
    {
        this.sharpness = sharpness;
        this.meshes = meshes;
        this.files = files;
        this.json = json;
        this.ply = ply;
        this.workPlanner = workPlanner;
        this.workExecutor = workExecutor;
    }

    public IReadOnlyDictionary<string, PhotographSharpnessMap> Measure(RunContext context, ReconstructionScene scene, Action<OperationProgress> progress)
    {
        var project = context.ProcessingProject;
        var cancellation = context.Cancellation;
        var photos = project.Images.ToDictionary(photo => photo.Id);
        var cameraPhotos = scene.Cameras.Select(camera => photos[camera.ImageId]).ToArray();
        var focus = ReadSharpness(context.Store, project.Settings, cameraPhotos, progress, cancellation, context.DepthSharpness);
        context.DepthSharpness = null;
        progress(new OperationProgress("Prepare photograph selection", "Loading geometry and visibility evidence…"));

        return focus;
    }

    public void Refine(RunContext context, MeshStageInputs inputs, MeshDepthContext depth, string geometryDirectory,
        string directory, Action<OperationProgress> progress)
    {
        var project = context.ProcessingProject;
        var cancellation = context.Cancellation;
        using var work = context.Work?.CreateScope();
        var inferredPath = Path.Combine(geometryDirectory, "inferred-surface.json");
        var reportPath = Path.Combine(directory, "mesh.report.json");
        JsonObject report;
        using (var stream = File.OpenRead(reportPath))
        {
            report = JsonNode.Parse(stream)!.AsObject();
        }

        depth.InferredSurface = File.Exists(inferredPath) ? context.ReadData<Surface>(inferredPath) : null;
        var voxelSize = report["voxelSize"]?.GetValue<double>() ?? throw new InvalidDataException("Mesh report is missing its voxel size.");
        depth.InferredTolerance = Math.Max(1e-6, voxelSize * .5);
        var geometry = context.ReadData<Surface>(Path.Combine(geometryDirectory, "mesh.json"));
        var refined = meshes.AssignCameras(project, inputs.Scene, inputs.Maps, geometry, cancellation,
            retainUnobserved: true, operationProgress: progress, work: work, depthContext: depth);
        var changed = Enumerable.Range(0, geometry.Faces.Count).Count(face => geometry.SourceImages[face] != refined.SourceImages[face]);
        var coverage = SurfacePhotographCoverage.Measure(refined, cancellation);
        files.AtomicData(Path.Combine(directory, "mesh.json"), refined, cancellation);
        ply.Write(Path.Combine(directory, "mesh.ply"), refined.Vertices, refined.Faces);
        report["photographCoverage"] = JsonNode.Parse(json.Encode(coverage));
        report["inferredColourFaces"] = coverage.InferredFaces;
        report["sharpnessRefinedFaces"] = changed;
        files.AtomicJson(reportPath, report);
        context.ReportProgress("mesh", $"Local sharpness refined {changed:N0} face photographs; geometry and visibility constraints are unchanged.");
    }

    internal IReadOnlyDictionary<string, PhotographSharpnessMap> ReadSharpness(IProjectPaths paths, Settings settings,
        IReadOnlyList<Photo> cameraPhotos, Action<OperationProgress> progress, CancellationToken cancellation,
        IReadOnlyDictionary<string, PhotographSharpnessMap>? prepared = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var plan = workPlanner.Sharpness(settings, cameraPhotos);
        var sources = cameraPhotos.Select(photo => paths.PathFor(photo.Source)).ToArray();
        var results = new PhotographSharpnessMap[cameraPhotos.Count];
        progress(new OperationProgress("Measure photograph sharpness", "Measuring local photographic detail…", 0, cameraPhotos.Count, "photographs"));
        workExecutor.Run(cameraPhotos.Count, plan.Workers,
            index => prepared != null && prepared.TryGetValue(sources[index], out var saved)
                ? saved : sharpness.Read(sources[index], cancellation),
            (index, result) =>
            {
                results[index] = result;
                // Ordered publication runs only on the coordinator, never inside
                // a decoder worker or concurrently with another progress callback.
                progress(new OperationProgress("Measure photograph sharpness", "Measuring local photographic detail…", index + 1, cameraPhotos.Count, "photographs"));
            }, cancellation);

        var focus = new Dictionary<string, PhotographSharpnessMap>();
        for (var index = 0; index < cameraPhotos.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            focus[cameraPhotos[index].Id] = results[index];
        }

        return focus;
    }
}
