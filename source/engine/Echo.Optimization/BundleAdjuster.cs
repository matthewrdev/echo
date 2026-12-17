using System.Runtime.InteropServices;
using Echo.Models;
using Echo.Compute;
using Echo.Telemetry;
using Echo.Geometry;

namespace Echo.Optimization;

public sealed class BundleAdjuster : IBundleAdjuster
{
    private readonly IPerformanceTrace? trace;
    private readonly IBundleLinearSolver solver;
    private readonly IComputeService? compute;
    private readonly IWorkPacing? pacing;

    public BundleAdjuster(IBundleLinearSolver solver, IPerformanceTrace? trace = null, IWorkPacing? pacing = null, IComputeService? compute = null)
    {
        this.compute = compute;
        this.pacing = pacing;
        this.solver = solver;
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
        var imageLookup = new Dictionary<string, Photo>(project.Images.Count, StringComparer.Ordinal);
        foreach (var photo in project.Images)
        {
            imageLookup.Add(photo.Id, photo);
        }

        var photos = new Photo[cameras.Count];
        var initial = new CameraState[cameras.Count];
        var oldCameras = new CameraState[cameras.Count];
        var precisePositions = new BundlePositionAccuracy?[cameras.Count];
        for (var i = 0; i < cameras.Count; i++)
        {
            photos[i] = imageLookup[cameras[i].ImageId];
            initial[i] = new CameraState(cameras[i]);
            var position = photos[i].Gps;
            double? verticalUncertainty = null;
            foreach (var hint in project.Hints)
            {
                var applies = hint.Enabled && hint.Type == "camera" && hint.ImageId == photos[i].Id;
                if (applies && hint.Position != null)
                {
                    position = hint.Position;
                    verticalUncertainty = hint.VerticalUncertaintyMetres;
                }
            }

            if (scene.Origin != null && position != null)
            {
                initial[i] = initial[i] with
                {
                    Centre = CameraGeometry.ToLocal(position, scene.Origin).Array
                };
                var ellipsoidalFrame = GeographicCoordinates.HasEllipsoidalHeight(scene.Origin)
                    && GeographicCoordinates.HasEllipsoidalHeight(position);
                if (ellipsoidalFrame && verticalUncertainty is > 0)
                {
                    precisePositions[i] = new BundlePositionAccuracy(
                        1 / CameraGeometry.Square(Math.Max(.01, position.UncertaintyMetres)),
                        1 / CameraGeometry.Square(Math.Max(.01, verticalUncertainty.Value)));
                }
            }
        }

        for (var i = 0; i < cameras.Count; i++)
        {
            if (cameras[i].FocalPixels <= 0)
            {
                cameras[i].FocalPixels = photos[i].FocalPixels;
            }
        }

        reporting.Report(new OperationProgress("Build bundle tracks", "Linking multi-view observations"));
        var tracks = BuildTracks(photos, cameras, pairs, cancellation, cache);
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
        var control = BuildControlObservations(project, scene, groundControlIds);
        MeasureErrors(tracks, photos, cameras, lens, residuals, cancellation);
        var report = new BundleReport
        {
            InitialMedianError = Median(residuals)
        };
        scene.Bundle = report;
        var hasPreciseReference = precisePositions.Count(position => position != null) >= 3;
        // A local reconstruction has seven gauge freedoms: the first pose and
        // one scale coordinate. Fixing the whole second centre also freezes
        // its baseline direction, preventing correction of a noisy seed pose.
        var scaleAxis = cameras.Count > 1
            ? Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(cameras[1].Centre[axis] - cameras[0].Centre[axis]))
            : 0;
        var parameter = 0;
        var cameraIndices = new int[cameras.Count][];
        for (var i = 0; i < cameras.Count; i++)
        {
            cameraIndices[i] = new int[6];
            for (var j = 0; j < 6; j++)
            {
                var anchorsFirstPose = i == 0 && (!hasPreciseReference || j >= 3);
                var anchorsLocalScale = scene.Origin == null && i == 1 && j == scaleAxis;
                var fixedGauge = control.Count == 0 && (anchorsFirstPose || anchorsLocalScale);
                cameraIndices[i][j] = fixedGauge ? -1 : parameter++;
            }
        }

        var groups = new Dictionary<string, int>();
        var focalIndices = new int[cameras.Count];
        for (var i = 0; i < cameras.Count; i++)
        {
            var key = $"{photos[i].Camera}:{photos[i].Width}:{photos[i].Height}:{photos[i].FocalPixels:G8}";
            if (!groups.TryGetValue(key, out var index))
            {
                index = parameter++;
                groups[key] = index;
            }

            focalIndices[i] = index;
        }

        var radialIndex = parameter;
        var dimension = calibrate ? 9 : 7;
        if (calibrate)
        {
            if (groups.Count != 1 || control.Count != 0)
            {
                throw new EchoException("Radial calibration requires one camera group without survey constraints.", 5);
            }

            parameter += 2;
        }

        var lambda = .001;
        var priorWeight = 1.0 / 100;
        var limit = Echo.Resources.ResourceSizing.Workers(tracks.Count, 6, minimumItems: 2048);
        using var lease = compute?.Resources?.Schedule("Reduce bundle columns", parameter, 0, limit, cancellation);
        var workers = lease?.Allocation.Workers ?? pacing?.LimitWorkers(limit) ?? limit;
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        double Cost()
        {
            // Compute independent losses in parallel. The reduction order governs step acceptance.
            EvaluateLosses(tracks, photos, cameras, lens, offsets, residuals, options);
            double cost = 0;
            foreach (var contribution in residuals)
            {
                cost += contribution;
            }

            if (scene.Origin != null && control.Count == 0)
            {
                for (var i = hasPreciseReference ? 0 : 1; i < cameras.Count; i++)
                {
                    if (precisePositions[i] is { } accuracy)
                    {
                        var delta = new V3(cameras[i].Centre) - new V3(initial[i].Centre);
                        cost += accuracy.HorizontalWeight * (delta.X * delta.X + delta.Z * delta.Z)
                            + accuracy.VerticalWeight * delta.Y * delta.Y;
                    }
                    else if (photos[i].Gps != null && i > 0)
                    {
                        cost += (new V3(cameras[i].Centre) - new V3(initial[i].Centre)).Length * (new V3(cameras[i].Centre) - new V3(initial[i].Centre)).Length * priorWeight;
                    }
                }
            }

            foreach (var observation in control)
            {
                var ci = observation.Camera;
                var projected = CameraGeometry.ProjectPoint(photos[ci], cameras[ci], observation.Position);
                if (projected == null)
                {
                    cost += 100000;
                    continue;
                }

                var scale = 1000.0 / photos[ci].Width;
                var dx = (observation.Pixel[0] - projected.Value.X) * scale;
                var dy = (observation.Pixel[1] - projected.Value.Y) * scale;
                var error = Math.Sqrt(dx * dx + dy * dy);
                cost += 4 * (error < 3 ? error * error : 6 * error - 9);
            }

            foreach (var group in groups.Values)
            {
                var i = Array.IndexOf(focalIndices, group);
                var log = Math.Log(cameras[i].FocalPixels / photos[i].FocalPixels);
                cost += log * log * 100;
            }

            return cost;
        }

        var evaluation = new Evaluation();
        Span<int> indices = stackalloc int[dimension];
        Span<double> ju = stackalloc double[dimension];
        Span<double> jv = stackalloc double[dimension];
        reporting.Report(new OperationProgress("Evaluate bundle cost", "Measuring initial reprojection error"));
        var cost = Cost();
        var oldPoints = GC.AllocateUninitializedArray<V3>(tracks.Count);
        Span<double> cameraStep = stackalloc double[6];
        Span<double> pointRightHandSide = stackalloc double[3];
        Span<double> pointStep = stackalloc double[3];
        var h = new double[checked(parameter * parameter)];
        var b = new double[parameter];
        var delta = new double[parameter];
        var blocks = new PointBlock[tracks.Count];
        trace?.Measurement("Bundle cameras per solve", cameras.Count, "cameras");
        trace?.Measurement("Bundle tracks per solve", tracks.Count, "tracks");
        trace?.Measurement("Bundle observations per solve", tracks.Sum(track => (long)track.Observations.Count), "observations");
        trace?.Measurement("Bundle camera system dimension", parameter, "parameters");
        trace?.Measurement("Bundle dense matrix size", (long)parameter * parameter * sizeof(double), "bytes");
        var lookup = new int[parameter];
        for (var i = 0; i < blocks.Length; i++)
        {
            blocks[i] = new PointBlock(tracks[i], cameraIndices, focalIndices, radialIndex, dimension, lookup);
        }

        var eliminator = new SchurEliminator(blocks, parameter, solver.UsesLowerTriangleOnly, workers, cancellation);
        var assembler = new BundleAssembler(photos, cameras, tracks, blocks, cameraIndices, focalIndices, radialIndex,
            dimension, eliminator, solver.UsesLowerTriangleOnly, workers, pacing, cancellation);
        trace?.Measurement("Bundle assembly workers", workers, "workers");
        for (var iteration = 0; iteration < project.Settings.BundleIterations; iteration++)
        {
            trace?.Measurement("Bundle attempted iterations", 1, "iterations");
            reporting.Report(new OperationProgress("Assemble bundle system", "Accumulating camera and point constraints"), iteration);
            cancellation.ThrowIfCancellationRequested();
            h.AsSpan().Clear();
            b.AsSpan().Clear();
            assembler.Assemble(lens, h, b);

            if (scene.Origin != null && control.Count == 0)
            {
                for (var i = hasPreciseReference ? 0 : 1; i < cameras.Count; i++)
                {
                    var accuracy = precisePositions[i];
                    if (accuracy == null && (photos[i].Gps == null || i == 0))
                    {
                        continue;
                    }

                    for (var axis = 0; axis < 3; axis++)
                    {
                        var index = cameraIndices[i][axis];
                        if (index < 0)
                        {
                            continue;
                        }

                        var weight = (axis == 1 ? accuracy?.VerticalWeight : accuracy?.HorizontalWeight) ?? priorWeight;
                        h[index * parameter + index] += weight;
                        b[index] += (initial[i].Centre[axis] - cameras[i].Centre[axis]) * weight;
                    }
                }
            }

            foreach (var observation in control)
            {
                var ci = observation.Camera;
                if (!evaluation.Project(new PreparedBundleCamera(photos[ci], cameras[ci]), observation.Position))
                {
                    continue;
                }

                var scale = 1000.0 / photos[ci].Width;
                var ru = (observation.Pixel[0] - evaluation.U) * scale;
                var rv = (observation.Pixel[1] - evaluation.V) * scale;
                var weight = 4 * Math.Min(1, 3 / Math.Max(Math.Sqrt(ru * ru + rv * rv), 1e-9));
                cameraIndices[ci].AsSpan().CopyTo(indices);
                indices[6] = focalIndices[ci];
                for (var j = 0; j < 6; j++)
                {
                    ju[j] = evaluation.CameraU[j] * scale;
                    jv[j] = evaluation.CameraV[j] * scale;
                }

                ju[6] = evaluation.FocalU * scale;
                jv[6] = evaluation.FocalV * scale;
                for (var row = 0; row < indices.Length; row++)
                {
                    var index = indices[row];
                    b[index] += weight * (ju[row] * ru + jv[row] * rv);
                    for (var column = 0; column < indices.Length; column++)
                    {
                        h[indices[column] * parameter + index] += weight * (ju[row] * ju[column] + jv[row] * jv[column]);
                    }
                }
            }

            foreach (var group in groups.Values)
            {
                var ci = Array.IndexOf(focalIndices, group);
                h[group * parameter + group] += 100;
                b[group] -= Math.Log(cameras[ci].FocalPixels / photos[ci].FocalPixels) * 100;
            }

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

            for (var i = 0; i < cameras.Count; i++)
            {
                oldCameras[i] = new CameraState(cameras[i]);
            }

            for (var i = 0; i < tracks.Count; i++)
            {
                oldPoints[i] = tracks[i].Point;
            }

            for (var i = 0; i < cameras.Count; i++)
            {
                var step = cameraStep;
                for (var axis = 0; axis < 6; axis++)
                {
                    var index = cameraIndices[i][axis];
                    step[axis] = index < 0 ? 0 : delta[index];
                }

                var translation = new V3(step[0], step[1], step[2]);
                if (translation.Length > 3)
                {
                    translation = translation.Unit * 3;
                }

                cameras[i].Centre = (new V3(cameras[i].Centre) + translation).Array;
                var rotation = new V3(step[3], step[4], step[5]);
                if (rotation.Length > .07)
                {
                    rotation = rotation.Unit * .07;
                }

                cameras[i].Rotation = CameraGeometry.Multiply(cameras[i].Rotation, Exponential(rotation));
                cameras[i].FocalPixels = Math.Clamp(cameras[i].FocalPixels * Math.Exp(Math.Clamp(delta[focalIndices[i]], -.025, .025)), photos[i].FocalPixels * .65, photos[i].FocalPixels * 1.5);
            }

            for (var i = 0; i < tracks.Count; i++)
            {
                var block = blocks[i];
                var rhs = pointRightHandSide;
                block.B.CopyTo(rhs);
                foreach (var cross in block.Cross)
                {
                    var update = delta[cross.Key];
                    rhs[0] -= cross.X * update;
                    rhs[1] -= cross.Y * update;
                    rhs[2] -= cross.Z * update;
                }

                Multiply(block.Inverse, rhs, pointStep);
                var step = new V3(pointStep[0], pointStep[1], pointStep[2]);
                if (step.Length > 5)
                {
                    step = step.Unit * 5;
                }

                tracks[i].Point += step;
            }

            reporting.Report(new OperationProgress("Evaluate bundle update", "Checking reprojection improvement"), iteration);
            var previousLens = lens;
            if (calibrate)
            {
                lens = new RadialLens(lens.K1 + delta[radialIndex], lens.K2 + delta[radialIndex + 1]);
            }

            var nextCost = Cost();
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
                    UpdateScene(scene, tracks, photos, lens);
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
                for (var i = 0; i < cameras.Count; i++)
                {
                    oldCameras[i].Restore(cameras[i]);
                }

                for (var i = 0; i < tracks.Count; i++)
                {
                    tracks[i].Point = oldPoints[i];
                }

                lambda *= 10;
            }
        }

        reporting.Report(new OperationProgress("Finalize bundle tracks", "Removing inconsistent observations"));
        MeasureErrors(tracks, photos, cameras, lens, residuals, cancellation);
        // Keep residuals in observation order for trimming and scene output.
        var sorted = eliminator.Scratch(residuals.Length);
        if (sorted.Length < residuals.Length)
        {
            sorted = GC.AllocateUninitializedArray<double>(residuals.Length);
        }

        residuals.AsSpan().CopyTo(sorted);
        report.FinalUntrimmedMedianError = Median(sorted);
        var retained = TrimTracks(tracks, residuals);
        if (tracks.Count < 20)
        {
            throw new EchoException("Joint refinement left too few consistent tracks. Inspect matching and supply stronger overlap.", 5);
        }

        report.Tracks = tracks.Count;
        report.Observations = tracks.Sum(t => t.Observations.Count);
        residuals.AsSpan(0, retained).CopyTo(sorted);
        report.FinalMedianError = Median(sorted[..retained]);
        report.MaximumCameraMovementMetres = cameras.Select((c, i) => (new V3(c.Centre) - new V3(initial[i].Centre)).Length).Max();
        foreach (var camera in cameras)
        {
            camera.Source += "; joint bundle adjustment";
        }

        UpdateScene(scene, tracks, photos, lens, residuals);
        if (checkpoint != null && (previewRequested?.Invoke() ?? true))
        {
            checkpoint(scene);
        }

        return lens;
    }

    private List<BundleControlObservation> BuildControlObservations(ProjectData project, ReconstructionScene scene,
        IReadOnlySet<string>? groundControlIds)
    {
        if (groundControlIds is not { Count: > 0 } || scene.Origin == null)
        {
            return [];
        }

        var indices = new Dictionary<string, int>(scene.Cameras.Count, StringComparer.Ordinal);
        for (var index = 0; index < scene.Cameras.Count; index++)
        {
            indices.Add(scene.Cameras[index].ImageId, index);
        }

        var result = new List<BundleControlObservation>();
        foreach (var hint in project.Hints)
        {
            var selected = hint.Enabled && hint.Type == "ground-control" && groundControlIds.Contains(hint.Id);
            if (!selected)
            {
                continue;
            }

            var position = CameraGeometry.ToLocal(hint.Position!, scene.Origin);
            result.Add(new BundleControlObservation(indices[hint.ImageId], position, hint.Pixel!));
            result.Add(new BundleControlObservation(indices[hint.OtherImageId!], position, hint.OtherPixel!));
        }

        return result;
    }

    private List<Track> BuildTracks(Photo[] photos, List<CameraPose> cameras, IReadOnlyList<ImagePair> pairs, CancellationToken cancellation, BundleTrackCache? cache)
    {
        var cameraLookup = cameras.Select((c, i) => new
        {
            c.ImageId,
            Index = i
        }).ToDictionary(c => c.ImageId, c => c.Index);
        var verified = new List<Match>?[pairs.Count];
        var limit = Echo.Resources.ResourceSizing.Workers(pairs.Count, 6);
        using (var lease = compute?.Resources?.Schedule("Verify bundle pairs", pairs.Count, 0, limit, cancellation))
        {
            var workers = lease?.Allocation.Workers ?? pacing?.LimitWorkers(limit) ?? limit;
            var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
            Parallel.For(0, pairs.Count, options, index =>
            {
                pacing?.Checkpoint(cancellation);
                var pair = pairs[index];
                if (cameraLookup.TryGetValue(pair.A, out var a) && cameraLookup.TryGetValue(pair.B, out var b))
                {
                    var threshold = Math.Max(photos[a].Width, photos[b].Width) / 1000.0;
                    verified[index] = PairGeometryVerificationCache.Inliers(pair, threshold, cancellation);
                }
            });
        }

        var topology = cache?.Find(photos, verified);
        if (topology == null)
        {
            topology = ConnectTracks(pairs, cameraLookup, verified, cancellation);
            cache?.Store(photos, verified, topology);
        }

        return TriangulateTracks(photos, cameras, topology, cancellation);
    }

    private List<Observation[]> ConnectTracks(IReadOnlyList<ImagePair> pairs, Dictionary<string, int> cameraLookup,
        List<Match>?[] verified, CancellationToken cancellation)
    {
        var links = new List<Link>(verified.Sum(matches => matches?.Count ?? 0));
        for (var index = 0; index < pairs.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (verified[index] is not { } matches)
            {
                continue;
            }

            var a = cameraLookup[pairs[index].A];
            var b = cameraLookup[pairs[index].B];
            foreach (var match in matches)
            {
                links.Add(new Link
                {
                    A = new Observation
                    {
                        Camera = a,
                        Pixel = match.A
                    },
                    B = new Observation
                    {
                        Camera = b,
                        Pixel = match.B
                    },
                    Score = match.Manual ? -1 : match.Score,
                    Ordinal = links.Count
                });
            }
        }

        var nodes = new List<Observation>();
        var parents = new List<int>();
        var sets = new List<TrackCameraSet?>();
        var lookup = new Dictionary<ObservationKey, int>();
        int Add(Observation observation)
        {
            var key = new ObservationKey(observation.Camera, (long)Math.Round(observation.Pixel[0] * 10), (long)Math.Round(observation.Pixel[1] * 10));
            ref var index = ref CollectionsMarshal.GetValueRefOrAddDefault(lookup, key, out var exists);
            if (exists)
            {
                return index;
            }

            index = nodes.Count;
            nodes.Add(observation);
            parents.Add(index);
            sets.Add(null);
            return index;
        }

        int Root(int i)
        {
            while (parents[i] != i)
            {
                parents[i] = parents[parents[i]];
                i = parents[i];
            }

            return i;
        }

        // The ordinal preserves the original stable OrderBy tie behavior.
        links.Sort((left, right) =>
        {
            var score = left.Score.CompareTo(right.Score);
            return score != 0 ? score : left.Ordinal.CompareTo(right.Ordinal);
        });
        foreach (var link in links)
        {
            var a = Root(Add(link.A));
            var b = Root(Add(link.B));
            var firstSet = sets[a];
            var secondSet = sets[b];
            var overlaps = firstSet == null
                ? secondSet?.Contains(nodes[a].Camera) ?? nodes[a].Camera == nodes[b].Camera
                : secondSet == null ? firstSet.Contains(nodes[b].Camera) : firstSet.Overlaps(secondSet);
            if (a == b || overlaps)
            {
                continue;
            }

            if ((sets[a]?.Count ?? 1) < (sets[b]?.Count ?? 1))
            {
                var swap = a;
                a = b;
                b = swap;
            }

            parents[b] = a;
            var combined = sets[a] ??= new TrackCameraSet(cameraLookup.Count, nodes[a].Camera);
            if (sets[b] is { } merged)
            {
                combined.MergeDisjoint(merged);
            }
            else
            {
                combined.AddDisjoint(nodes[b].Camera);
            }

            sets[b] = null;
        }

        // Assign groups on first encounter to preserve GroupBy order even when the root comes later.
        var counts = new int[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            counts[Root(i)]++;
        }

        var topology = new List<Observation[]>();
        var groups = new int[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var root = Root(i);
            if (groups[root] == 0)
            {
                if (counts[root] < 3)
                {
                    continue;
                }

                topology.Add(new Observation[counts[root]]);
                groups[root] = topology.Count;
                counts[root] = 0;
            }

            topology[groups[root] - 1][counts[root]++] = nodes[i];
        }

        return topology;
    }

    private List<Track> TriangulateTracks(Photo[] photos, List<CameraPose> cameras, List<Observation[]> topology, CancellationToken cancellation)
    {
        const int batch = 256;
        var limit = Echo.Resources.ResourceSizing.Workers(topology.Count, 6, minimumItems: 2048);
        using var lease = compute?.Resources?.Schedule("Triangulate bundle tracks", topology.Count, 0, limit, cancellation);
        var workers = lease?.Allocation.Workers ?? pacing?.LimitWorkers(limit) ?? limit;
        var results = new Track?[topology.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        Parallel.For(0, (topology.Count + batch - 1) / batch, options, partition =>
        {
            pacing?.Checkpoint(cancellation);
            var end = Math.Min(topology.Count, (partition + 1) * batch);
            for (var index = partition * batch; index < end; index++)
            {
                results[index] = TriangulateTrack(photos, cameras, topology[index]);
            }
        });

        var tracks = new List<Track>(results.Length);
        foreach (var track in results)
        {
            if (track != null)
            {
                tracks.Add(track);
            }
        }

        return tracks;
    }

    private Track? TriangulateTrack(Photo[] photos, List<CameraPose> cameras, Observation[] observations)
    {
        Span<double> h = stackalloc double[9];
        Span<double> rhs = stackalloc double[3];
        Span<double> inverse = stackalloc double[9];
        Span<double> position = stackalloc double[3];
        Span<double> ray = stackalloc double[3];
        h.Clear();
        rhs.Clear();
        foreach (var o in observations)
        {
            var camera = cameras[o.Camera];
            var direction = CameraGeometry.Rotate(camera.Rotation, CameraGeometry.Ray(photos[o.Camera], o.Pixel, camera)).Unit;
            ray[0] = direction.X;
            ray[1] = direction.Y;
            ray[2] = direction.Z;
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                {
                    var value = (i == j ? 1 : 0) - ray[i] * ray[j];
                    h[i * 3 + j] += value;
                    rhs[i] += value * camera.Centre[j];
                }
            }
        }

        V3 point;
        try
        {
            Inverse3(h, inverse);
            Multiply(inverse, rhs, position);
            point = new V3(position[0], position[1], position[2]);
        }
        catch (EchoException)
        {
            return null;
        }

        var finite = double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);
        if (!finite)
        {
            return null;
        }

        var valid = new List<Observation>(observations.Length);
        foreach (var observation in observations)
        {
            if (Error(point, observation, photos, cameras) < 30)
            {
                valid.Add(observation);
            }
        }

        return valid.Count < 3 ? null : new Track { Point = point, Observations = valid };
    }

    private V3? Project(Photo photo, CameraPose camera, V3 point, RadialLens lens)
    {
        var pinhole = CameraGeometry.ProjectPoint(photo, camera, point);
        if (pinhole is not { } projected || lens == default)
        {
            return pinhole;
        }

        var x = projected.X - photo.Width * .5;
        var y = projected.Y - photo.Height * .5;
        var factor = lens.Scale((x * x + y * y) / CameraGeometry.Square(camera.FocalPixels));
        return new V3(photo.Width * .5 + factor * x, photo.Height * .5 + factor * y, projected.Z);
    }

    private double Error(V3 point, Observation observation, Photo[] photos, List<CameraPose> cameras, RadialLens lens = default)
    {
        var p = Project(photos[observation.Camera], cameras[observation.Camera], point, lens);
        if (p == null)
        {
            return double.PositiveInfinity;
        }

        return Math.Sqrt(Math.Pow(p.Value.X - observation.Pixel[0], 2) + Math.Pow(p.Value.Y - observation.Pixel[1], 2)) * 1000 / photos[observation.Camera].Width;
    }

    private void EvaluateLosses(List<Track> tracks, Photo[] photos, List<CameraPose> cameras, RadialLens lens,
        int[] offsets, double[] losses, ParallelOptions options)
    {
        const int batch = 512;
        void EvaluateBatch(int partition)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            var first = partition * batch;
            var end = Math.Min(tracks.Count, first + batch);
            var index = offsets[first];
            for (var i = first; i < end; i++)
            {
                var track = tracks[i];
                foreach (var observation in track.Observations)
                {
                    var photo = photos[observation.Camera];
                    var p = Project(photo, cameras[observation.Camera], track.Point, lens);
                    if (p == null)
                    {
                        losses[index++] = 100000;
                        continue;
                    }

                    var scale = 1000.0 / photo.Width;
                    var error = Math.Sqrt(Math.Pow(p.Value.X - observation.Pixel[0], 2) + Math.Pow(p.Value.Y - observation.Pixel[1], 2)) * scale;
                    losses[index++] = error < 3 ? error * error : 6 * error - 9;
                }
            }
        }

        var batches = (tracks.Count + batch - 1) / batch;
        if (options.MaxDegreeOfParallelism == 1 || batches < 4)
        {
            for (var i = 0; i < batches; i++)
            {
                EvaluateBatch(i);
            }

            return;
        }

        Parallel.For(0, batches, options, EvaluateBatch);
    }

    private void MeasureErrors(List<Track> tracks, Photo[] photos, List<CameraPose> cameras, RadialLens lens,
        double[] errors, CancellationToken cancellation)
    {
        var index = 0;
        foreach (var track in tracks)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var observation in track.Observations)
            {
                errors[index++] = Error(track.Point, observation, photos, cameras, lens);
            }
        }
    }

    private double Median(Span<double> values)
    {
        values.Sort();
        return values.Length == 0 ? 0 : values[values.Length / 2];
    }

    private int TrimTracks(List<Track> tracks, double[] errors)
    {
        var read = 0;
        var write = 0;
        foreach (var track in tracks)
        {
            var start = write;
            var observations = track.Observations;
            var kept = 0;
            for (var i = 0; i < observations.Count; i++)
            {
                var error = errors[read++];
                if (error < 4)
                {
                    observations[kept++] = observations[i];
                    errors[write++] = error;
                }
            }

            observations.RemoveRange(kept, observations.Count - kept);
            if (kept < 3)
            {
                write = start;
            }
        }

        tracks.RemoveAll(track => track.Observations.Count < 3);
        return write;
    }

    private void UpdateScene(ReconstructionScene scene, List<Track> tracks, Photo[] photos, RadialLens lens, double[]? errors = null)
    {
        scene.Points.Clear();
        var visible = new List<Observation>();
        var visibleErrors = new List<double>();
        var offset = 0;
        foreach (var track in tracks)
        {
            visible.Clear();
            visibleErrors.Clear();
            foreach (var observation in track.Observations)
            {
                var error = errors == null ? Error(track.Point, observation, photos, scene.Cameras, lens) : errors[offset++];
                if (error < 4)
                {
                    visible.Add(observation);
                    visibleErrors.Add(error);
                }
            }

            if (visible.Count < 3)
            {
                continue;
            }

            var a = visible[0];
            for (var index = 1; index < visible.Count; index++)
            {
                var b = visible[index];
                scene.Points.Add(new CloudPoint
                {
                    Position = track.Point.Array,
                    ImageA = photos[a.Camera].Id,
                    ImageB = photos[b.Camera].Id,
                    PixelA = a.Pixel,
                    PixelB = b.Pixel,
                    Error = visibleErrors[index] * photos[b.Camera].Width / 1000
                });
            }
        }
    }

    private void Multiply(ReadOnlySpan<double> matrix, ReadOnlySpan<double> vector, Span<double> result)
    {
        for (var row = 0; row < 3; row++)
        {
            result[row] = matrix[row * 3] * vector[0] + matrix[row * 3 + 1] * vector[1] + matrix[row * 3 + 2] * vector[2];
        }
    }

    private void Inverse3(ReadOnlySpan<double> matrix, Span<double> inverse)
    {
        Matrix3Inverter.Invert(matrix, inverse);
    }

    private double[] Exponential(V3 rotationVector)
    {
        var angle = rotationVector.Length;
        if (angle < 1e-12)
        {
            return [1, 0, 0, 0, 1, 0, 0, 0, 1];
        }

        var n = rotationVector / angle;
        var c = Math.Cos(angle);
        var s = Math.Sin(angle);
        var t = 1 - c;
        return [c + n.X * n.X * t, n.X * n.Y * t - n.Z * s, n.X * n.Z * t + n.Y * s, n.Y * n.X * t + n.Z * s, c + n.Y * n.Y * t, n.Y * n.Z * t - n.X * s, n.Z * n.X * t - n.Y * s, n.Z * n.Y * t + n.X * s, c + n.Z * n.Z * t];
    }
}
