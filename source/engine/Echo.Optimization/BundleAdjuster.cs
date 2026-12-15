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

        var control = BuildControlObservations(project, scene, groundControlIds);
        var report = new BundleReport
        {
            InitialMedianError = MedianError(tracks, photos, cameras)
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
        double Cost()
        {
            double cost = 0;
            foreach (var track in tracks)
            {
                foreach (var observation in track.Observations)
                {
                    var p = Project(photos[observation.Camera], cameras[observation.Camera], track.Point, lens);
                    if (p == null)
                    {
                        cost += 100000;
                        continue;
                    }

                    var scale = 1000.0 / photos[observation.Camera].Width;
                    var error = Math.Sqrt(Math.Pow(p.Value.X - observation.Pixel[0], 2) + Math.Pow(p.Value.Y - observation.Pixel[1], 2)) * scale;
                    cost += error < 3 ? error * error : 6 * error - 9;
                }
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
        Span<double> pu = stackalloc double[3];
        Span<double> pv = stackalloc double[3];
        reporting.Report(new OperationProgress("Evaluate bundle cost", "Measuring initial reprojection error"));
        var cost = Cost();
        var oldPoints = new V3[tracks.Count];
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

        var limit = Echo.Resources.ResourceSizing.Workers(tracks.Count, 6, minimumItems: 2048);
        using var lease = compute?.Resources?.Schedule("Reduce bundle columns", parameter, 0, limit, cancellation);
        var workers = lease?.Allocation.Workers ?? pacing?.LimitWorkers(limit) ?? limit;
        var eliminator = new SchurEliminator(blocks, parameter, solver.UsesLowerTriangleOnly, workers, cancellation);
        for (var iteration = 0; iteration < project.Settings.BundleIterations; iteration++)
        {
            trace?.Measurement("Bundle attempted iterations", 1, "iterations");
            reporting.Report(new OperationProgress("Assemble bundle system", "Accumulating camera and point constraints"), iteration);
            cancellation.ThrowIfCancellationRequested();
            h.AsSpan().Clear();
            b.AsSpan().Clear();
            for (var trackIndex = 0; trackIndex < tracks.Count; trackIndex++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (trackIndex % 256 == 0)
                {
                    pacing?.Checkpoint(cancellation);
                }

                var track = tracks[trackIndex];
                var block = blocks[trackIndex];
                block.Reset();
                for (var observationIndex = 0; observationIndex < track.Observations.Count; observationIndex++)
                {
                    var observation = track.Observations[observationIndex];
                    var ci = observation.Camera;
                    if (!Evaluate(photos[ci], cameras[ci], track.Point, evaluation))
                    {
                        continue;
                    }

                    var scale = 1000.0 / photos[ci].Width;
                    if (calibrate)
                    {
                        indices[7] = radialIndex;
                        indices[8] = radialIndex + 1;
                        evaluation.ApplyLens(lens, cameras[ci].FocalPixels, scale, ju, jv);
                    }

                    var ru = (observation.Pixel[0] - evaluation.U) * scale;
                    var rv = (observation.Pixel[1] - evaluation.V) * scale;
                    var error = Math.Sqrt(ru * ru + rv * rv);
                    var weight = Math.Min(1, 3 / Math.Max(error, 1e-9));
                    cameraIndices[ci].AsSpan().CopyTo(indices);
                    indices[6] = focalIndices[ci];
                    for (var j = 0; j < 6; j++)
                    {
                        ju[j] = evaluation.CameraU[j] * scale;
                        jv[j] = evaluation.CameraV[j] * scale;
                    }

                    ju[6] = evaluation.FocalU * scale;
                    jv[6] = evaluation.FocalV * scale;
                    for (var j = 0; j < 3; j++)
                    {
                        pu[j] = evaluation.PointU[j] * scale;
                        pv[j] = evaluation.PointV[j] * scale;
                    }

                    for (var j = 0; j < 3; j++)
                    {
                        block.B[j] += weight * (pu[j] * ru + pv[j] * rv);
                        for (var k = 0; k < 3; k++)
                        {
                            block.H[j * 3 + k] += weight * (pu[j] * pu[k] + pv[j] * pv[k]);
                        }
                    }

                    for (var j = 0; j < indices.Length; j++)
                    {
                        var row = indices[j];
                        if (row < 0)
                        {
                            continue;
                        }

                        b[row] += weight * (ju[j] * ru + jv[j] * rv);
                        ref var cross = ref block.GetCross(observationIndex * dimension + j, row);
                        cross.X += weight * (ju[j] * pu[0] + jv[j] * pv[0]);
                        cross.Y += weight * (ju[j] * pu[1] + jv[j] * pv[1]);
                        cross.Z += weight * (ju[j] * pu[2] + jv[j] * pv[2]);

                        for (var k = 0; k < indices.Length; k++)
                        {
                            if (indices[k] >= 0)
                            {
                                h[indices[k] * parameter + row] += weight * (ju[j] * ju[k] + jv[j] * jv[k]);
                            }
                        }
                    }
                }
            }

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
                if (!Evaluate(photos[ci], cameras[ci], observation.Position, evaluation))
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
                block.B.AsSpan().CopyTo(rhs);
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
        report.FinalUntrimmedMedianError = MedianError(tracks, photos, cameras, lens);
        foreach (var track in tracks)
        {
            track.Observations = track.Observations.Where(o => Error(track.Point, o, photos, cameras, lens) < 4).ToList();
        }

        tracks = tracks.Where(t => t.Observations.Count >= 3).ToList();
        if (tracks.Count < 20)
        {
            throw new EchoException("Joint refinement left too few consistent tracks. Inspect matching and supply stronger overlap.", 5);
        }

        report.Tracks = tracks.Count;
        report.Observations = tracks.Sum(t => t.Observations.Count);
        report.FinalMedianError = MedianError(tracks, photos, cameras, lens);
        report.MaximumCameraMovementMetres = cameras.Select((c, i) => (new V3(c.Centre) - new V3(initial[i].Centre)).Length).Max();
        foreach (var camera in cameras)
        {
            camera.Source += "; joint bundle adjustment";
        }

        UpdateScene(scene, tracks, photos, lens);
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
            if (lookup.TryGetValue(key, out var index))
            {
                return index;
            }

            index = nodes.Count;
            nodes.Add(observation);
            parents.Add(index);
            sets.Add(null);
            lookup[key] = index;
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

        var topology = new List<Observation[]>();
        foreach (var group in Enumerable.Range(0, nodes.Count).GroupBy(Root))
        {
            if (group.Count() >= 3)
            {
                topology.Add(group.Select(i => nodes[i]).ToArray());
            }
        }

        return topology;
    }

    private List<Track> TriangulateTracks(Photo[] photos, List<CameraPose> cameras, List<Observation[]> topology, CancellationToken cancellation)
    {
        var tracks = new List<Track>();
        Span<double> h = stackalloc double[9];
        Span<double> rhs = stackalloc double[3];
        Span<double> inverse = stackalloc double[9];
        Span<double> position = stackalloc double[3];
        Span<double> ray = stackalloc double[3];
        foreach (var observations in topology)
        {
            cancellation.ThrowIfCancellationRequested();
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
                continue;
            }

            var finite = double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);
            if (!finite)
            {
                continue;
            }

            var valid = observations.Where(o => Error(point, o, photos, cameras) < 30).ToList();
            if (valid.Count >= 3)
            {
                tracks.Add(new Track
                {
                    Point = point,
                    Observations = valid
                });
            }
        }

        return tracks;
    }

    private bool Evaluate(Photo photo, CameraPose camera, V3 point, Evaluation evaluation)
    {
        var rotation = camera.Rotation;
        ReadOnlySpan<double> inverse = stackalloc double[9]
        {
            rotation[0], rotation[3], rotation[6],
            rotation[1], rotation[4], rotation[7],
            rotation[2], rotation[5], rotation[8]
        };
        var delta = point - new V3(camera.Centre);
        var p = new V3(
            inverse[0] * delta.X + inverse[1] * delta.Y + inverse[2] * delta.Z,
            inverse[3] * delta.X + inverse[4] * delta.Y + inverse[5] * delta.Z,
            inverse[6] * delta.X + inverse[7] * delta.Y + inverse[8] * delta.Z);
        if (p.Z <= .001)
        {
            return false;
        }

        var f = CameraGeometry.Focal(photo, camera);
        ReadOnlySpan<double> u = stackalloc double[3] { f / p.Z, 0, -f * p.X / (p.Z * p.Z) };
        ReadOnlySpan<double> v = stackalloc double[3] { 0, f / p.Z, -f * p.Y / (p.Z * p.Z) };
        var pu = evaluation.PointU.AsSpan();
        var pv = evaluation.PointV.AsSpan();
        pu.Clear();
        pv.Clear();
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                pu[i] += u[j] * inverse[j * 3 + i];
                pv[i] += v[j] * inverse[j * 3 + i];
            }
        }

        ReadOnlySpan<double> skew = stackalloc double[9] { 0, -p.Z, p.Y, p.Z, 0, -p.X, -p.Y, p.X, 0 };
        var cu = evaluation.CameraU.AsSpan();
        var cv = evaluation.CameraV.AsSpan();
        cu.Clear();
        cv.Clear();
        for (var i = 0; i < 3; i++)
        {
            cu[i] = -pu[i];
            cv[i] = -pv[i];
            for (var j = 0; j < 3; j++)
            {
                cu[i + 3] += u[j] * skew[j * 3 + i];
                cv[i + 3] += v[j] * skew[j * 3 + i];
            }
        }

        evaluation.U = f * p.X / p.Z + photo.Width * .5;
        evaluation.V = f * p.Y / p.Z + photo.Height * .5;
        evaluation.FocalU = f * p.X / p.Z;
        evaluation.FocalV = f * p.Y / p.Z;
        return true;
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

    private double MedianError(List<Track> tracks, Photo[] photos, List<CameraPose> cameras, RadialLens lens = default)
    {
        var values = tracks.SelectMany(t => t.Observations.Select(o => Error(t.Point, o, photos, cameras, lens))).Order().ToArray();
        return values.Length == 0 ? 0 : values[values.Length / 2];
    }

    private void UpdateScene(ReconstructionScene scene, List<Track> tracks, Photo[] photos, RadialLens lens)
    {
        scene.Points.Clear();
        var visible = new List<Observation>();
        foreach (var track in tracks)
        {
            visible.Clear();
            foreach (var observation in track.Observations)
            {
                if (Error(track.Point, observation, photos, scene.Cameras, lens) < 4)
                {
                    visible.Add(observation);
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
                    Error = Error(track.Point, b, photos, scene.Cameras, lens) * photos[b.Camera].Width / 1000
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
