using Echo.Compute;
using Echo.Models;
using Echo.Geometry;
using Echo.Optimization;
using Echo.Telemetry;

namespace Echo.Reconstruction;

/// <summary>Seeds structure from verified image pairs and incrementally extends it with registered cameras.</summary>
public sealed class VisualReconstructor : IVisualReconstructor
{
    private const int MaximumGrowthAttempts = 3;
    private const int MaximumSeedCandidates = 12;
    private readonly IBundleAdjuster bundleAdjuster;
    private readonly IComputeService? compute;
    private readonly IPerformanceTrace? trace;
    private readonly int maximumWorkers;
    private readonly IWorkPacing? pacing;

    public VisualReconstructor(IBundleAdjuster bundleAdjuster,
        IComputeService? compute = null,
        IPerformanceTrace? trace = null, int maximumWorkers = 0, IWorkPacing? pacing = null)
    {
        this.pacing = pacing;
        this.bundleAdjuster = bundleAdjuster;
        this.compute = compute;
        this.trace = trace;
        ArgumentOutOfRangeException.ThrowIfNegative(maximumWorkers);
        this.maximumWorkers = maximumWorkers;
    }

    public ReconstructionScene? TryAlignVerified(ProjectData project, List<ImagePair> pairs,
        CancellationToken cancellation, Action<ReconstructionScene>? checkpoint = null, Action<OperationProgress>? progress = null, Func<bool>? previewRequested = null)
    {
        var reporting = new ReconstructionProgress(progress, trace);
        var priors = CameraPriorBuilder.Build(project);
        var geographicCameras = priors.Values.Count(prior => prior.Position != null);
        var insufficientReference = geographicCameras > 0 && geographicCameras < 3;
        if (priors.Count < 3 || insufficientReference)
        {
            return null;
        }

        ReconstructionScene? scene = null;
        var attempts = 0;
        var stagnantAttempts = 0;
        var photos = WorkingProject(project).Images.ToDictionary(photo => photo.Id, StringComparer.Ordinal);
        var candidates = pairs.Where(pair => pair.Matches.Count >= 100)
            .OrderByDescending(pair => SeedScore(pair, priors)).Take(MaximumSeedCandidates);
        foreach (var seed in candidates)
        {
            cancellation.ThrowIfCancellationRequested();
            if (attempts == MaximumGrowthAttempts)
            {
                reporting.Report(new OperationProgress("Select visual seed", "Seed recovery reached its three-attempt limit; keeping the best supported reconstruction."));
                break;
            }

            ReconstructionScene? candidate;
            try
            {
                candidate = Seed(photos, seed, project.Settings.ComputeBackend, cancellation, progress);
                if (candidate == null)
                {
                    continue;
                }

                attempts++;
                reporting.Report(new OperationProgress("Select visual seed", $"Testing visual seed {attempts} of at most {MaximumGrowthAttempts}."));
                candidate = Extend(project, pairs, candidate, cancellation, progress);
            }
            catch (EchoException error) when (error.ExitCode == 5)
            {
                reporting.Report(new OperationProgress("Select visual seed", $"Seed could not form a stable reconstruction: {error.Message}"));
                continue;
            }

            if (candidate?.Bundle is not { FinalMedianError: <= 2.5 })
            {
                continue;
            }

            var improvesCoverage = scene == null || candidate.Cameras.Count > scene.Cameras.Count;
            var improvesSupport = scene != null && candidate.Cameras.Count == scene.Cameras.Count
                && candidate.Bundle.Observations > scene.Bundle!.Observations;
            if (improvesCoverage || improvesSupport)
            {
                scene = candidate;
                if (checkpoint != null && (previewRequested?.Invoke() ?? true))
                {
                    checkpoint(scene);
                }
            }

            stagnantAttempts = improvesCoverage ? 0 : stagnantAttempts + 1;
            // A few disconnected or unusable inputs must not trigger another full
            // registration and bundle solve after a well-supported result.
            var hasUsefulCoverage = scene != null && scene.Cameras.Count * 10 >= photos.Count * 9;
            var hasPointSupport = scene != null && scene.Points.Count >= scene.Cameras.Count * 20;
            if (hasUsefulCoverage && hasPointSupport)
            {
                reporting.Report(new OperationProgress("Select visual seed",
                    $"Accepted supported reconstruction · {scene!.Cameras.Count}/{photos.Count} cameras; remaining photos stay unregistered."));
                break;
            }

            if (stagnantAttempts >= 2)
            {
                reporting.Report(new OperationProgress("Select visual seed", "Stopping seed recovery: two attempts added no camera coverage."));
                break;
            }
        }

        if (scene == null)
        {
            return null;
        }

        scene.Warnings.Add("Experimental: visual camera registration and shared focal refinement; GPS supplies a robust similarity reference. No lens-distortion calibration or survey control.");

        reporting.Report(new OperationProgress("Reference visual reconstruction", "Aligning the visual frame to consistent GPS positions"));
        var georeferenced = SceneGeoreferencer.TryApply(scene, priors, new Random(817), cancellation);
        if (geographicCameras > 0 && !georeferenced)
        {
            // A straight flight line cannot fix rotation around that line.
            // Preserve the metadata-based metric fallback instead of silently
            // feeding arbitrary visual units to metric depth settings.
            return null;
        }

        if (scene.Origin is { } origin && GeographicCoordinates.HasEllipsoidalHeight(origin)
            && scene.Cameras.Count(camera => priors[camera.ImageId].VerticalUncertaintyMetres.HasValue) >= 3)
        {
            reporting.Report(new OperationProgress("Refine surveyed camera priors", "Applying horizontal and vertical camera accuracies"));
            bundleAdjuster.Refine(project, scene, pairs, cancellation, checkpoint, progress);
        }

        if (checkpoint != null && (previewRequested?.Invoke() ?? true))
        {
            checkpoint(scene);
        }
        return scene;
    }

    public ReconstructionScene? TryExtend(ProjectData project, List<ImagePair> pairs, ReconstructionScene scene,
        CancellationToken cancellation, Action<OperationProgress>? progress = null)
    {
        var enabled = project.Images.Where(photo => photo.Enabled).Select(photo => photo.Id).ToHashSet(StringComparer.Ordinal);
        var compatible = scene.Cameras.Count >= 3 && scene.Points.Count > 0
            && scene.Cameras.All(camera => enabled.Contains(camera.ImageId));
        if (!compatible)
        {
            return null;
        }

        return Extend(project, pairs, scene, cancellation, progress);
    }

    private ReconstructionScene? Extend(ProjectData project, List<ImagePair> pairs, ReconstructionScene scene,
        CancellationToken cancellation, Action<OperationProgress>? progress)
    {
        var reporting = new ReconstructionProgress(progress, trace);
        var working = WorkingProject(project);
        var photos = working.Images.ToDictionary(photo => photo.Id, StringComparer.Ordinal);
        var calibrationGroups = photos.Values.ToDictionary(photo => photo.Id,
            photo => $"{photo.Camera}:{photo.Width}:{photo.Height}:{photo.FocalPixels:G8}", StringComparer.Ordinal);
        if (scene.Cameras.All(camera => camera.FocalPixels > 0))
        {
            UpdateCalibrations(photos, calibrationGroups, scene.Cameras);
        }
        scene.Unplaced.Clear();
        var registered = scene.Cameras.Select(camera => camera.ImageId).ToHashSet(StringComparer.Ordinal);

        var cache = new BundleTrackCache();
        var registrationPass = 0;
        while (registered.Count < photos.Count)
        {
            cancellation.ThrowIfCancellationRequested();
            registrationPass++;
            reporting.Report(new OperationProgress("Register visual cameras", $"Registration pass {registrationPass} · {registered.Count:N0}/{photos.Count:N0} cameras placed"));
            var registrationPoints = VisualRegistrationLandmarks.Build(scene, photos, pairs, cancellation);
            var registrationIndex = new CameraRegistrationIndex(pairs, registrationPoints, cancellation);
            var candidates = photos.Values.Where(photo => !registered.Contains(photo.Id)).ToArray();
            var poses = new CameraPose?[candidates.Length];
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = Echo.Resources.ResourceSizing.Workers(candidates.Length,
                    Math.Min(maximumWorkers == 0 ? 16 : maximumWorkers, compute?.Resources?.AvailableWorkers ?? int.MaxValue)),
                CancellationToken = cancellation
            };
            // Every candidate sees the same completed bundle. Merge in photo order
            // so worker scheduling cannot change the next triangulation pass.
            if (pacing != null)
            {
                options.MaxDegreeOfParallelism = pacing.LimitWorkers(options.MaxDegreeOfParallelism);
            }

            Parallel.For(0, candidates.Length, options, index =>
            {
                pacing?.Checkpoint(cancellation);
                poses[index] = CameraRegistrar.Register(candidates[index], registrationIndex, new Random(93), cancellation);
            });

            var added = false;
            foreach (var pose in poses)
            {
                if (pose == null)
                {
                    continue;
                }

                scene.Cameras.Add(pose);
                registered.Add(pose.ImageId);
                added = true;
            }

            if (!added)
            {
                break;
            }

            SparseTriangulator.Build(scene, photos, pairs, cancellation, working.Settings.ComputeBackend,
                null, compute, trace, progress);
            // Registration gets the latest estimates, but bundle constraints always use imported calibration.
            bundleAdjuster.Refine(project, scene, pairs, cancellation, null, progress, cache: cache);
            UpdateCalibrations(photos, calibrationGroups, scene.Cameras);
        }

        if (scene.Cameras.Count < 3)
        {
            return null;
        }

        bundleAdjuster.Refine(project, scene, pairs, cancellation, null, progress, cache: cache);
        foreach (var id in photos.Keys)
        {
            if (!registered.Contains(id))
            {
                scene.Unplaced.Add(id);
            }
        }

        return scene;
    }

    private ReconstructionScene? Seed(Dictionary<string, Photo> photos, ImagePair pair, ComputeBackend backend,
        CancellationToken cancellation, Action<OperationProgress>? progress)
    {
        cancellation.ThrowIfCancellationRequested();
        var relative = CameraGeometry.EstimateRelative(photos[pair.A], photos[pair.B], pair.Matches, cancellation);
        if (relative == null)
        {
            return null;
        }

        var rotation = CameraGeometry.Transpose(relative.Rotation);
        var scene = new ReconstructionScene
        {
            Frame = "unreferenced local frame, arbitrary scale",
            Cameras =
            [
                new CameraPose { ImageId = pair.A, Source = "visual-seed" },
                new CameraPose
                {
                    ImageId = pair.B,
                    Source = "visual-seed",
                    Rotation = rotation,
                    Centre = (CameraGeometry.Rotate(rotation, new V3(relative.Translation)) * -1).Array
                }
            ]
        };
        SparseTriangulator.Build(scene, photos, [pair], cancellation, backend, null, compute, trace, progress);
        if (scene.Points.Count >= 100)
        {
            return scene;
        }

        return null;
    }

    private double SeedScore(ImagePair pair, IReadOnlyDictionary<string, CameraPrior> priors)
    {
        var a = priors[pair.A].Position;
        var b = priors[pair.B].Position;
        // GPS is useful for preferring a baseline, but does not define the
        // camera poses or discard tracks before visual registration.
        var baseline = a == null || b == null ? 1 : Math.Min(20, CameraGeometry.ToLocal(a, b).Length);
        return pair.Matches.Count * baseline;
    }

    private ProjectData WorkingProject(ProjectData project)
    {
        var working = new ProjectData { Settings = project.Settings, Hints = project.Hints };
        foreach (var photo in project.Images)
        {
            if (!photo.Enabled)
            {
                continue;
            }
            // Calibration evolves during incremental registration. Keep those
            // estimates local; imported metadata and the run snapshot are immutable.
            working.Images.Add(new Photo
            {
                Id = photo.Id,
                Camera = photo.Camera,
                Width = photo.Width,
                Height = photo.Height,
                FocalPixels = photo.FocalPixels,
                Gps = photo.Gps,
                Attitude = photo.Attitude
            });
        }

        return working;
    }

    private void UpdateCalibrations(Dictionary<string, Photo> photos,
        Dictionary<string, string> groups, List<CameraPose> cameras)
    {
        var estimates = cameras.GroupBy(camera => groups[camera.ImageId])
            .ToDictionary(group => group.Key, group => group.Select(camera => camera.FocalPixels).Order().ElementAt(group.Count() / 2));
        foreach (var photo in photos.Values)
        {
            if (estimates.TryGetValue(groups[photo.Id], out var focal))
            {
                photo.FocalPixels = focal;
            }
        }
    }
}
