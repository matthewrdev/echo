using Echo.Models;
using Echo.Compute;
using Echo.Telemetry;

namespace Echo.Optimization;

public sealed class BundleAdjuster : IBundleAdjuster
{
    private readonly IPerformanceTrace? trace;
    private readonly IBundleLinearSolver solver;
    private readonly IComputeService? compute;
    private readonly IWorkPacing? pacing;
    private readonly BundleTrackTriangulator triangulator;

    public BundleAdjuster(IBundleLinearSolver solver, IPerformanceTrace? trace = null, IWorkPacing? pacing = null, IComputeService? compute = null)
    {
        this.compute = compute;
        this.pacing = pacing;
        this.solver = solver;
        triangulator = new BundleTrackTriangulator(compute, pacing);
        this.trace = trace;
    }

    public string SolverImplementation => solver.Implementation;

    /// <summary>Refines scene cameras, shared focal lengths and sparse points by robust bundle adjustment.</summary>
    /// <remarks>Uses Levenberg-Marquardt-style damping and Schur point elimination before solving the camera system.</remarks>
    /// <seealso href="https://www.cs.jhu.edu/~misha/ReadingSeminar/Papers/Triggs00.pdf">Triggs et al. (2000), Bundle Adjustment: A Modern Synthesis</seealso>
    public void Refine(ProjectData project,
        ReconstructionScene scene,
        IReadOnlyList<ImagePair> pairs,
        CancellationToken cancellation,
        Action<ReconstructionScene>? checkpoint = null, Action<OperationProgress>? progress = null,
        IReadOnlySet<string>? groundControlIds = null, Func<bool>? previewRequested = null, BundleTrackCache? cache = null)
    {
        Solve(project, scene, pairs, cancellation, checkpoint, progress, groundControlIds, previewRequested, false, cache);
    }

    public RadialLens RefineRadial(ProjectData project, ReconstructionScene scene, IReadOnlyList<ImagePair> pairs,
        CancellationToken cancellation, Action<OperationProgress>? progress = null, BundleTrackCache? cache = null)
    {
        var common = scene.Cameras.Select(camera => camera.FocalPixels).Order().ElementAt(scene.Cameras.Count / 2);
        foreach (var camera in scene.Cameras)
        {
            camera.FocalPixels = common;
        }

        return Solve(project, scene, pairs, cancellation, null, progress, null, null, true, cache);
    }

    private RadialLens Solve(ProjectData project, ReconstructionScene scene, IReadOnlyList<ImagePair> pairs,
        CancellationToken cancellation, Action<ReconstructionScene>? checkpoint, Action<OperationProgress>? progress,
        IReadOnlySet<string>? groundControlIds, Func<bool>? previewRequested, bool calibrate, BundleTrackCache? cache)
    {
        var lens = default(RadialLens);
        var reporting = new BundleProgress(progress, trace, project.Settings.BundleIterations);
        var cameras = scene.Cameras;
        var priors = new BundleCameraPriors(project, scene);
        var photos = priors.Photos;

        reporting.Report(new OperationProgress("Build bundle tracks", "Linking multi-view observations"));
        var tracks = triangulator.Build(photos, cameras, pairs, cancellation, cache);
        if (tracks.Count < 20)
        {
            throw new EchoException($"Only {tracks.Count} consistent multi-image tracks. More overlap or stronger features are needed for joint camera refinement.", 5);
        }

        var offsets = new int[tracks.Count + 1];
        for (var i = 0; i < tracks.Count; i++)
        {
            offsets[i + 1] = checked(offsets[i] + tracks[i].Observations.Count);
        }

        var residuals = GC.AllocateUninitializedArray<double>(offsets[^1]);
        var constraints = new BundleCameraConstraints(project, scene, priors, groundControlIds);
        BundleResiduals.MeasureErrors(tracks, photos, cameras, lens, residuals, cancellation);
        var report = new BundleReport
        {
            InitialMedianError = BundleResiduals.Median(residuals)
        };
        scene.Bundle = report;
        var layout = constraints.Layout(scene, calibrate);
        var parameter = layout.Count;
        var lambda = .001;
        var limit = Echo.Resources.ResourceSizing.Workers(tracks.Count, 6, minimumItems: 2048);
        using var lease = compute?.Resources?.Schedule("Reduce bundle columns", parameter, 0, limit, cancellation);
        var workers = lease?.Allocation.Workers ?? pacing?.LimitWorkers(limit) ?? limit;
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        var objective = new BundleCostEvaluator(tracks, cameras, constraints, layout, options, offsets, residuals);
        var update = new BundleStep(cameras, tracks);
        reporting.Report(new OperationProgress("Evaluate bundle cost", "Measuring initial reprojection error"));
        var cost = objective.Evaluate(lens);
        var h = new double[checked(parameter * parameter)];
        var b = new double[parameter];
        var delta = new double[parameter];
        var blocks = new PointBlock[tracks.Count];
        trace?.Measurement("Bundle cameras per solve", cameras.Count, "cameras");
        trace?.Measurement("Bundle tracks per solve", tracks.Count, "tracks");
        trace?.Measurement("Bundle observations per solve", residuals.Length, "observations");
        trace?.Measurement("Bundle camera system dimension", parameter, "parameters");
        trace?.Measurement("Bundle dense matrix size", (long)parameter * parameter * sizeof(double), "bytes");
        var lookup = new int[parameter];
        for (var i = 0; i < blocks.Length; i++)
        {
            blocks[i] = new PointBlock(tracks[i], layout.CameraIndices, layout.FocalIndices, layout.RadialIndex, layout.Dimension, lookup);
        }

        var eliminator = new SchurEliminator(blocks, parameter, solver.UsesLowerTriangleOnly, workers, cancellation);
        var assembler = new BundleAssembler(photos, cameras, tracks, blocks, layout.CameraIndices, layout.FocalIndices, layout.RadialIndex,
            layout.Dimension, eliminator, solver.UsesLowerTriangleOnly, workers, pacing, cancellation);
        trace?.Measurement("Bundle assembly workers", workers, "workers");
        for (var iteration = 0; iteration < project.Settings.BundleIterations; iteration++)
        {
            trace?.Measurement("Bundle attempted iterations", 1, "iterations");
            reporting.Report(new OperationProgress("Assemble bundle system", "Accumulating camera and point constraints"), iteration);
            cancellation.ThrowIfCancellationRequested();
            h.AsSpan().Clear();
            b.AsSpan().Clear();
            assembler.Assemble(lens, h, b);
            constraints.Accumulate(layout, h, b);

            for (var i = 0; i < parameter; i++)
            {
                h[i * parameter + i] += lambda * Math.Max(1e-5, h[i * parameter + i]);
            }

            reporting.Report(new OperationProgress("Eliminate bundle points", "Reducing the camera system"), iteration);
            eliminator.Reduce(blocks, lambda, h, b);

            reporting.Report(new OperationProgress("Solve bundle camera system", "Solving camera increments"), iteration);
            trace?.Measurement($"Bundle {solver.Implementation} solves", 1, "solves");
            if (!solver.TrySolve(parameter, h, b, delta, cancellation))
            {
                trace?.Measurement("Bundle factorisation failures", 1, "iterations");
                lambda *= 10;
                continue;
            }

            update.Apply(layout, photos, blocks, delta);

            reporting.Report(new OperationProgress("Evaluate bundle update", "Checking reprojection improvement"), iteration);
            var previousLens = lens;
            if (calibrate)
            {
                lens = new RadialLens(lens.K1 + delta[layout.RadialIndex], lens.K2 + delta[layout.RadialIndex + 1]);
            }

            var nextCost = objective.Evaluate(lens);
            if (double.IsFinite(nextCost) && nextCost < cost)
            {
                var improvement = cost - nextCost;
                cost = nextCost;
                lambda = Math.Max(1e-7, lambda * .4);
                report.AcceptedIterations++;
                trace?.Measurement("Bundle accepted updates", 1, "iterations");
                var previewDue = iteration % 5 == 4 && checkpoint != null;
                if (previewDue && (previewRequested?.Invoke() ?? true))
                {
                    BundleSceneWriter.Update(scene, tracks, photos, lens);
                    checkpoint!(scene);
                }

                if (improvement < .000001 * Math.Max(1, cost))
                {
                    break;
                }
            }
            else
            {
                lens = previousLens;
                trace?.Measurement("Bundle rejected updates", 1, "iterations");
                update.Restore();

                lambda *= 10;
            }
        }

        reporting.Report(new OperationProgress("Finalize bundle tracks", "Removing inconsistent observations"));
        BundleSceneWriter.Finish(scene, tracks, photos, lens, residuals, eliminator, priors.InitialCentres, report, cancellation);
        if (checkpoint != null && (previewRequested?.Invoke() ?? true))
        {
            checkpoint(scene);
        }

        return lens;
    }
}
