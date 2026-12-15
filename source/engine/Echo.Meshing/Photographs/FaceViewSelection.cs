using Echo.Compute;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Photographs;

internal static class FaceViewSelection
{
    public static int[] Select(Surface mesh, IReadOnlyList<DepthView> views, IReadOnlyDictionary<string, Photo> photos,
        CancellationToken cancellation, Action<string>? progress = null, PhotographSelectionProgress? selectionProgress = null, WorkBuffers? work = null,
        IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto, bool optimizeSeams = true,
        IReadOnlyDictionary<string, PhotographSharpnessMap>? sharpness = null, IReadOnlyList<bool>? inferredFaces = null,
        bool forCompletion = false)
    {
        using var scratch = work?.CreateScope();
        var reporter = selectionProgress ?? new PhotographSelectionProgress(progress);
        using var candidateWork = scratch?.CreateScope(preferResident: true);
        // Completion uses only the winning view. Seam candidates and edge scales
        // can otherwise retain millions of records that are never consumed.
        var candidates = optimizeSeams ? new FaceViewCandidateStore(mesh.Faces.Count, candidateWork, cancellation) : null;
        var scales = optimizeSeams ? new double[mesh.Faces.Count] : null;
        var selected = new int[mesh.Faces.Count];
        Array.Fill(selected, -1);
        reporter.Start(PhotographSelectionPhase.BuildVisibilityIndex);
        using var visibility = new SurfaceTriangleIndex(mesh, cancellation, scratch);
        var sourcePhotos = new Photo[views.Count];
        for (var index = 0; index < views.Count; index++)
        {
            sourcePhotos[index] = photos[views[index].Camera.ImageId];
        }
        using (var occlusion = SurfaceOcclusionPreparation.Open(compute, backend, visibility, cancellation))
        {
            reporter.Start(PhotographSelectionPhase.CheckMeasuredVisibility, mesh.Faces.Count);
            FaceViewEvaluation.Evaluate(visibility, occlusion, views, sourcePhotos, candidates, scales, selected,
                false, reporter, cancellation, scratch, sharpness, inferredFaces, forCompletion);
            reporter.Complete();
            var missing = 0;
            for (var face = 0; face < selected.Length; face++)
            {
                if (selected[face] < 0 && inferredFaces?[face] != true)
                {
                    missing++;
                }
            }
            reporter.Start(PhotographSelectionPhase.CheckCompletedGaps, views.Count > 0 ? missing : 0);
            var hasGaps = missing > 0 && views.Count > 0;
            var completionOnly = forCompletion && !optimizeSeams && sharpness == null;
            var cpuOnly = occlusion == null || occlusion.UsesCpuOnly;
            if (hasGaps && completionOnly && cpuOnly)
            {
                CompletionGapSelection.Select(visibility, views, sourcePhotos, selected, inferredFaces, reporter, cancellation, scratch);
            }
            else if (hasGaps)
            {
                FaceViewEvaluation.Evaluate(visibility, occlusion, views, sourcePhotos, candidates, scales, selected,
                    true, reporter, cancellation, scratch, sharpness, inferredFaces, forCompletion);
            }

            reporter.Complete();
        }

        if (!optimizeSeams)
        {
            return selected;
        }

        reporter.Start(PhotographSelectionPhase.BuildSeamNeighbours);
        var neighbours = SurfaceTopologyBuilder.Build(mesh, cancellation, scratch).Neighbours;
        IList<double> penalties = candidateWork?.Filled(neighbours.Count, 0d, new DoubleRecordCodec(), cancellation) ?? new double[neighbours.Count];
        for (var index = 0; index < mesh.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = visibility.Triangle(index);
            ReadOnlySpan<V3> positions = [triangle.A, triangle.B, triangle.C];
            for (var corner = 0; corner < 3; corner++)
            {
                var slot = index * 3 + corner;
                var other = neighbours[slot];
                if (other < 0)
                {
                    continue;
                }

                var length = (positions[corner] - positions[(corner + 1) % 3]).Length;
                // Relief is already handled by visibility and the angular data
                // cost. Colour continuity should not disappear at every crease.
                penalties[slot] = .5 * Math.Clamp(2 * length / Math.Max(1e-12, scales![index] + scales[other]), .25, 2);
            }

            reporter.Update();
        }

        reporter.Start(PhotographSelectionPhase.ChooseCoherentPhotographs);
        FaceViewOptimizer.Optimize(candidates!, selected, neighbours, penalties, views.Count, cancellation, message => reporter.Update(message), candidateWork);
        return selected;
    }

    internal static void RetainDetail(List<FaceViewCandidate> candidates)
    {
        // Keep at least 90% of the best available linear photographic resolution.
        // Seam regularisation can choose among comparable views, but cannot spend
        // most of the available image detail just to avoid a source transition.
        var bestDensity = 0.0;
        foreach (var candidate in candidates)
        {
            bestDensity = Math.Max(bestDensity, candidate.Density);
        }

        var retained = 0;
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            if (candidate.Density >= bestDensity * .81)
            {
                candidates[retained++] = candidate;
            }
        }

        candidates.RemoveRange(retained, candidates.Count - retained);
        FaceViewCandidateRanking.RetainBest(candidates, 32);
    }

    internal static double Score(DepthView view, V3 a, V3 b, V3 c, V3 centre, double density, bool fallback = false,
        bool forCompletion = false)
    {
        ReadOnlySpan<V3> samples = [centre, BoundarySample(a, centre), BoundarySample(b, centre), BoundarySample(c, centre)];
        if (forCompletion)
        {
            samples = samples[..1];
        }

        var supported = 0;
        var centreSupported = false;
        var residual = 0.0;
        var localNormal = CameraGeometry.Rotate(view.Inverse, (b - a).Cross(c - a));
        var planeDistance = localNormal.Dot(CameraGeometry.Rotate(view.Inverse, centre - view.Centre));
        for (var index = 0; index < samples.Length; index++)
        {
            var observation = FaceViewDepthSampling.Sample(view, samples[index], localNormal, planeDistance);
            if (!observation.HasDepth)
            {
                continue;
            }

            var error = observation.Error;
            if (error > 1)
            {
                return 0;
            }

            centreSupported |= index == 0;
            supported++;
            residual += error;
        }

        if (fallback)
        {
            return centreSupported ? 0 : density;
        }

        if (!centreSupported && supported < 2)
        {
            return 0;
        }

        // A supported footprint is preferred to a triangle with only one
        // reliable sample, without removing cliffs whose depth maps have gaps.
        var confidence = .5 + .5 * supported / samples.Length;
        return confidence * density / (1 + .25 * residual / supported);
    }

    internal static V3 BoundarySample(V3 corner, V3 centre) => corner * .8 + centre * .2;
}
