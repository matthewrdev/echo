using Echo.Compute;
using Echo.Models;
using Echo.Storage.Resources;
using Echo.Storage;
using Echo.Telemetry;
using Echo.Texturing.Adaptive;
using Echo.Texturing.Charts;

namespace Echo.Texturing.Layout;

public sealed class TexturePatchBuilder : ITexturePatchBuilder
{
    private readonly ITextureChartOrienter orienter;
    private readonly IComputeService? compute;
    private readonly IPerformanceTrace? trace;
    private readonly ITextureChartWorkerPlanner? workers;

    public TexturePatchBuilder(ITextureChartOrienter orienter, IComputeService? compute = null,
        IPerformanceTrace? trace = null, ITextureChartWorkerPlanner? workers = null)
    {
        this.orienter = orienter;
        this.compute = compute;
        this.trace = trace;
        this.workers = workers;
    }

    public IReadOnlyList<TexturePatch> Build(ProjectData project, ReconstructionScene scene, Surface mesh,
        CancellationToken cancellation, IReadOnlyList<bool>? vegetationFaces = null, Action<string>? progress = null,
        WorkBuffers? work = null, IReadOnlyList<int>? priorityBands = null, Action<OperationProgress>? operationProgress = null,
        Action<TextureChartReport>? chartReport = null, TextureChartBoundaryPolicy boundaryPolicy = TextureChartBoundaryPolicy.Allocation)
    {
        if (vegetationFaces != null && vegetationFaces.Count != mesh.Faces.Count)
        {
            throw new ArgumentException("Expected one classification per surface face.", nameof(vegetationFaces));
        }

        if (project.Settings.TextureChartFaces < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(project), "A chart must allow at least one triangle.");
        }

        if (priorityBands != null && priorityBands.Count != mesh.Faces.Count)
        {
            throw new ArgumentException("Expected one priority band per surface face.", nameof(priorityBands));
        }

        var diagnostics = new TextureChartDiagnostics();
        string[] steps = ["Chart geometry", "Partition regions", "Parameterize charts", "Merge charts", "Orient charts"];
        operationProgress?.Invoke(new OperationProgress("UV charts", "Building texture chart geometry…") { Steps = steps, StepIndex = 0 });
        var inferred = TextureCompletionBudget.Classify(mesh);
        var automatic = boundaryPolicy == TextureChartBoundaryPolicy.Allocation && priorityBands == null && vegetationFaces == null;
        var photographed = inferred != null && scene.Cameras.Count > 0 && mesh.Faces.Count >= 2048;
        var adaptive = automatic && photographed && AdaptiveTexturePolicy.Enabled(project, work);
        // Chart searches repeatedly revisit topology and geometric records. Keep
        // these typed buffers resident when the shared budget permits, and release
        // them before the next layout candidate rather than at the end of baking.
        using var chartWork = work?.CreateScope(preferResident: true);
        TextureChartGeometry geometry;
        using (var building = trace?.Begin("Build texture chart geometry", PerformanceSpanKind.Operation))
        {
            geometry = new TextureChartGeometry(mesh, cancellation, chartWork) { Adaptive = adaptive };
            building?.Measure(mesh.Faces.Count);
        }

        var groups = ClassifyChartGroups(geometry, vegetationFaces, priorityBands, inferred,
            boundaryPolicy, project.Settings.TextureSize, diagnostics, cancellation);

        double[]? weights = null;
        List<List<int>> regions;
        operationProgress?.Invoke(new OperationProgress("UV charts", "Partitioning connected chart regions…") { Steps = steps, StepIndex = 1 });
        using (trace?.Begin("Partition texture chart regions", PerformanceSpanKind.Operation))
        {
            regions = adaptive
                ? AdaptiveCharts.Partition(geometry, project, scene, inferred!, groups!, diagnostics, chartWork,
                    cancellation, progress, out weights)
                : TextureChartRegions.Build(geometry, project.Settings.TextureChartFaces,
                    project.Settings.TextureChartAngle, groups, cancellation, diagnostics);
            diagnostics.InitialRegions = regions.Count;
        }

        List<TexturePatch> patches;
        var compactAtlas = project.Settings.TextureSize <= 1024;
        progress?.Invoke($"Parameterizing {regions.Count:N0} connected surface regions…");
        operationProgress?.Invoke(new OperationProgress("UV charts", "Parameterizing connected surface regions…", 0, regions.Count, "regions") { Steps = steps, StepIndex = 2 });
        using (var unwrapping = trace?.Begin("Parameterize texture charts", PerformanceSpanKind.Operation, PerformanceBackend.Mixed))
        {
            patches = UnwrapRegions(geometry, regions, project.Settings, compactAtlas, diagnostics, cancellation, completed =>
            {
                if (completed % 100 == 0 || completed == regions.Count)
                {
                    progress?.Invoke($"Parameterizing surface regions: {completed:N0}/{regions.Count:N0}…");
                    operationProgress?.Invoke(new OperationProgress("UV charts", "Parameterizing connected surface regions…", completed, regions.Count, "regions") { Steps = steps, StepIndex = 2 });
                }
            });

            unwrapping?.Measure(regions.Count);
        }

        operationProgress?.Invoke(new OperationProgress("UV charts", "Merging compatible UV charts…") { Steps = steps, StepIndex = 3 });
        using (trace?.Begin("Merge texture charts", PerformanceSpanKind.Operation, PerformanceBackend.Mixed))
        {
            patches = TextureChartMerger.Merge(geometry, patches, project.Settings.TextureChartFaces, groups, cancellation,
                progress, compute, project.Settings.ComputeBackend, trace, compactAtlas, diagnostics);
            patches = TextureChartGrowth.Grow(geometry, patches, project.Settings.TextureChartFaces, groups,
                cancellation, diagnostics, compactAtlas, progress);
            var consolidate = adaptive && project.Settings.MeshBoundaryTrim.UsesSubjectField();
            if (project.Settings.TextureJointSolve || consolidate)
            {
                patches = TextureChartJointMerger.Merge(geometry, patches, groups, cancellation, diagnostics,
                    compactAtlas, progress, compute, project.Settings.ComputeBackend, trace, consolidate ? weights : null);
            }

            patches = TextureChartBoundarySmoother.Smooth(geometry, patches, groups, cancellation, diagnostics);
        }

        operationProgress?.Invoke(new OperationProgress("UV charts", "Orienting UV charts…") { Steps = steps, StepIndex = 4 });
        using (trace?.Begin("Orient texture charts", PerformanceSpanKind.Operation))
        {
            foreach (var patch in patches)
            {
                orienter.Orient(patch);
            }

            patches = TextureChartExtentSplitter.Split(geometry, patches, project.Settings.TextureSize, orienter,
                cancellation, diagnostics);
        }

        LabelPatches(patches, groups, inferred != null && boundaryPolicy != TextureChartBoundaryPolicy.Geometry,
            vegetationFaces != null);
        if (weights != null)
        {
            ChartDetail.Assign(patches, weights, geometry.Areas, groups!);
        }

        ReportChartDiagnostics(geometry, patches, inferred, groups, diagnostics, cancellation, progress, chartReport);
        return patches.OrderByDescending(patch => patch.Bounds.Height).ToArray();
    }

    private int[]? ClassifyChartGroups(TextureChartGeometry geometry, IReadOnlyList<bool>? vegetationFaces,
        IReadOnlyList<int>? priorityBands, bool[]? inferred, TextureChartBoundaryPolicy boundaryPolicy,
        int atlasSize, TextureChartDiagnostics diagnostics, CancellationToken cancellation)
    {
        if (!Enum.IsDefined(boundaryPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(boundaryPolicy));
        }

        var sourceGroups = boundaryPolicy == TextureChartBoundaryPolicy.Geometry ? null : inferred;
        if (sourceGroups != null && boundaryPolicy == TextureChartBoundaryPolicy.Allocation)
        {
            sourceGroups = TextureAllocationGroups.Create(geometry, sourceGroups, diagnostics, cancellation);
        }

        var unclassified = vegetationFaces == null && priorityBands == null && sourceGroups == null;
        if (unclassified)
        {
            return null;
        }

        var groups = Enumerable.Range(0, geometry.Surface.Faces.Count).Select(face =>
            (priorityBands?[face] ?? 0) * 4 + (vegetationFaces?[face] == true ? 2 : 0) + (sourceGroups?[face] == true ? 1 : 0)).ToArray();
        if (boundaryPolicy == TextureChartBoundaryPolicy.Allocation)
        {
            var minimumArea = TextureChartLabelSmoothing.MinimumArea(geometry, groups, atlasSize);
            diagnostics.AbsorbedLabelFaces = TextureChartLabelSmoothing.Smooth(geometry, groups, minimumArea, cancellation);
        }

        return groups;
    }

    // Budgets follow the groups the charts were built from, so a chart that
    // absorbed a few speckled faces keeps its neighbours' allocation.
    private void LabelPatches(List<TexturePatch> patches, int[]? groups, bool labelInferred, bool labelVegetation)
    {
        if (groups == null)
        {
            return;
        }

        foreach (var patch in patches)
        {
            if (patch.Faces.Count == 0)
            {
                continue;
            }

            var group = groups[patch.Faces[0]];
            patch.Inferred = labelInferred ? (group & 1) != 0 : null;
            patch.Vegetation = labelVegetation ? (group & 2) != 0 : null;
        }
    }

    private void ReportChartDiagnostics(TextureChartGeometry geometry, List<TexturePatch> patches,
        bool[]? inferred, int[]? groups, TextureChartDiagnostics diagnostics, CancellationToken cancellation,
        Action<string>? progress, Action<TextureChartReport>? chartReport)
    {
        var report = diagnostics.Finish(geometry, patches, inferred, groups, cancellation);
        chartReport?.Invoke(report);
        progress?.Invoke($"UV diagnostics: {report.InitialRegions:N0} regions, {report.RecursiveSplits:N0} recursive splits, {report.FinalCharts:N0} final charts, {report.AbsorbedLabelFaces:N0} speckled label faces absorbed, {report.SmoothedBoundaryFaces:N0} notch triangles moved to smooth seams, {report.ExtentSplitCharts:N0} long sparse charts cut; {report.TopologyRejectedCandidates:N0} topology-blocked growth attempts and {report.FaceLimitedRegions:N0} face-limited regions.");
        foreach (var attempt in report.Attempts)
        {
            trace?.Measurement($"UV {attempt.Phase} {attempt.Method} {attempt.Failure}", attempt.Attempts, "attempts");
        }

        trace?.Measurement("Texture charts per layout", patches.Count, "charts");
    }

    private List<TexturePatch> UnwrapRegions(TextureChartGeometry geometry, List<List<int>> regions,
        Settings settings, bool compactAtlas, TextureChartDiagnostics diagnostics, CancellationToken cancellation,
        Action<int> progress)
    {
        var workerCount = workers?.Count(settings, regions.Count) ?? 1;
        using var lease = workerCount > 1 ? workers?.Reserve(settings, workerCount, cancellation) : null;
        if (workers?.UsesReservations == true)
        {
            workerCount = lease?.Allocation.Workers ?? 1;
        }

        trace?.Measurement("Texture chart workers", workerCount, "workers");
        var patches = new List<TexturePatch>();
        if (workerCount == 1)
        {
            var scratch = new TextureLinearSystem(0);
            for (var index = 0; index < regions.Count; index++)
            {
                Unwrap(geometry, regions[index], patches, cancellation, settings.ComputeBackend, scratch, compactAtlas, diagnostics);
                progress(index + 1);
            }

            return patches;
        }

        var results = new List<TexturePatch>[regions.Count];
        var completed = 0;
        var sync = new object();
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workerCount };
        Parallel.For(0, regions.Count, options, () => new TextureChartWorker(), (index, _, worker) =>
        {
            var result = new List<TexturePatch>();
            Unwrap(geometry, regions[index], result, cancellation, settings.ComputeBackend,
                worker.Scratch, compactAtlas, worker.Diagnostics);
            results[index] = result;
            lock (sync)
            {
                progress(++completed);
            }

            return worker;
        }, worker =>
        {
            lock (sync)
            {
                diagnostics.Merge(worker.Diagnostics);
            }
        });

        // Scheduling never changes face order, merge candidates or atlas ties.
        foreach (var result in results)
        {
            patches.AddRange(result);
        }

        return patches;
    }

    private void Unwrap(TextureChartGeometry geometry, List<int> faces, List<TexturePatch> patches,
        CancellationToken cancellation, ComputeBackend backend, TextureLinearSystem scratch, bool compactAtlas, TextureChartDiagnostics diagnostics)
    {
        cancellation.ThrowIfCancellationRequested();
        var chart = new TextureChartMesh(geometry, faces);
        var solution = TextureChartParameterizer.Solve(chart, cancellation, compute, backend, scratch,
            compactAtlas, diagnostics, "unwrap");
        if (solution.Accepted)
        {
            patches.Add(TextureChartPatch.Create(solution.Chart, faces, solution.Coordinates!));
            return;
        }

        if (faces.Count == 1)
        {
            throw new EchoException("Cannot unwrap a degenerate surface triangle.", 5);
        }

        diagnostics.RecursiveSplits++;
        var parts = TextureChartSplitter.Split(geometry, solution.Chart, faces, solution.Coordinates, cancellation);
        foreach (var part in parts)
        {
            Unwrap(geometry, part, patches, cancellation, backend, scratch, compactAtlas, diagnostics);
        }
    }
}
