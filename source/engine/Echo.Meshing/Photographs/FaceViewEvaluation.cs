using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Photographs;

internal static class FaceViewEvaluation
{
    public static void Evaluate(SurfaceTriangleIndex visibility, SurfaceOcclusionCompute? occlusion,
        IReadOnlyList<DepthView> views, Photo[] photos, FaceViewCandidateStore? candidates, double[]? scales,
        int[] selected, bool fallback, PhotographSelectionProgress reporter, CancellationToken cancellation, WorkBuffers? work = null,
        IReadOnlyDictionary<string, PhotographSharpnessMap>? sharpness = null, IReadOnlyList<bool>? inferredFaces = null,
        bool forCompletion = false)
    {
        using var batch = new SpatialCameraBatch(selected.Length, views.Count, work);
        var faceIndices = batch.Faces;
        var offsets = batch.Offsets;
        var cameras = batch.Cameras;
        var capacity = cameras.Length;
        var batchSize = faceIndices.Length;
        var options = new FaceViewCandidate[capacity];
        var boundaryVisibility = new bool[capacity];
        var rays = new SurfaceRay[capacity];
        var raySlots = new int[capacity];
        var hidden = new bool[capacity];
        var ends = new int[batchSize];
        var rayOffsets = new int[batchSize];
        var stage = work?.Resources;
        using var lease = stage?.Schedule("Photographic visibility", batch.Faces.Length, 0, stage.WorkerLimit, cancellation);
        var parallel = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = lease?.Allocation.Workers ?? Echo.Resources.ResourceSizing.Workers(batch.Faces.Length, minimumItems: 32)
        };
        var retained = new List<FaceViewCandidate>(views.Count);
        var triangles = new SurfaceTriangle[batchSize];
        batch.Visit(visibility, views, selected, fallback, inferredFaces, cancellation, EvaluateBatch);

        void EvaluateBatch(int count)
        {
            cancellation.ThrowIfCancellationRequested();
            Parallel.For(0, count, parallel, local =>
            {
                var face = faceIndices[local];
                var triangle = visibility.Triangle(face);
                triangles[local] = triangle;
                var centre = (triangle.A + triangle.B + triangle.C) / 3;
                var area = (triangle.B - triangle.A).Cross(triangle.C - triangle.A).Length;
                if (scales != null)
                {
                    scales[face] = Math.Sqrt(area);
                }
                var slot = offsets[local];
                for (var candidate = slot; candidate < offsets[local + 1]; candidate++)
                {
                    var view = cameras[candidate];
                    var footprint = FaceViewResolution.Measure(views[view], photos[view], triangle.A, triangle.B, triangle.C, area,
                        requireFullFootprint: !forCompletion);
                    var density = footprint.Density;
                    if (!(density > 0))
                    {
                        continue;
                    }

                    var score = FaceViewSelection.Score(views[view], triangle.A, triangle.B, triangle.C, centre, density, fallback, forCompletion);
                    if (score > 0)
                    {
                        if (sharpness != null && sharpness.TryGetValue(photos[view].Id, out var focus))
                        {
                            var point = views[view].Projection.Project(centre);
                            if (point.HasValue)
                            {
                                score *= focus.Sample(point.Value.X / photos[view].Width, point.Value.Y / photos[view].Height);
                            }
                        }

                        options[slot] = new FaceViewCandidate(view, score, density);
                        // Orienting a reconstruction normal needs a visible,
                        // depth-verified centre. Texture projection additionally
                        // requires visibility across the complete face footprint.
                        boundaryVisibility[slot] = !forCompletion && footprint.RequiresBoundaryVisibility;
                        slot++;
                    }
                }

                ends[local] = slot;
            });

            // Reuse bounded ray buffers for each footprint sample. Check the
            // centre first, so occluded candidates never pay for boundary rays.
            // Subpixel triangles need only the central geometric visibility ray.
            for (var sample = 0; sample < (forCompletion ? 1 : 4); sample++)
            {
                var rayCount = 0;
                for (var local = 0; local < count; local++)
                {
                    rayOffsets[local] = rayCount;
                    for (var slot = offsets[local]; slot < ends[local]; slot++)
                    {
                        var needed = sample == 0 || boundaryVisibility[slot];
                        if (needed && options[slot].Cost > 0)
                        {
                            rayCount++;
                        }
                    }
                }

                if (rayCount == 0)
                {
                    break;
                }

                Parallel.For(0, count, parallel, local =>
                {
                    var ray = rayOffsets[local];
                    var triangle = triangles[local];
                    var centre = (triangle.A + triangle.B + triangle.C) / 3;
                    var point = sample switch
                    {
                        1 => FaceViewSelection.BoundarySample(triangle.A, centre),
                        2 => FaceViewSelection.BoundarySample(triangle.B, centre),
                        3 => FaceViewSelection.BoundarySample(triangle.C, centre),
                        _ => centre
                    };
                    for (var slot = offsets[local]; slot < ends[local]; slot++)
                    {
                        var needed = sample == 0 || boundaryVisibility[slot];
                        var option = options[slot];
                        if (needed && option.Cost > 0)
                        {
                            raySlots[ray] = slot;
                            rays[ray++] = new SurfaceRay(views[option.View].Centre, point);
                        }
                    }
                });

                if (occlusion is { UsesCpuOnly: false })
                {
                    occlusion.Evaluate(rays.AsSpan(0, rayCount), hidden.AsSpan(0, rayCount), cancellation);
                }
                else
                {
                    Parallel.For(0, rayCount, parallel, ray => hidden[ray] = visibility.HasOccluder(rays[ray].Start, rays[ray].End));
                }

                for (var ray = 0; ray < rayCount; ray++)
                {
                    if (hidden[ray])
                    {
                        options[raySlots[ray]] = default;
                    }
                }
            }

            for (var local = 0; local < count; local++)
            {
                var face = faceIndices[local];
                if (candidates == null)
                {
                    selected[face] = Winner(options.AsSpan(offsets[local], ends[local] - offsets[local]));
                    reporter.Increment();
                    continue;
                }

                retained.Clear();
                for (var slot = offsets[local]; slot < ends[local]; slot++)
                {
                    var option = options[slot];
                    if (option.Cost > 0)
                    {
                        retained.Add(option);
                    }
                }

                FaceViewSelection.RetainDetail(retained);
                if (retained.Count > 0)
                {
                    selected[face] = retained[0].View;
                    var best = retained[0].Cost;
                    for (var option = 0; option < retained.Count; option++)
                    {
                        retained[option] = retained[option] with
                        {
                            Cost = -Math.Log(retained[option].Cost / best)
                        };
                    }
                }

                candidates.Set(face, retained);
                reporter.Increment();
            }
        }
    }

    // Without seam optimisation only the highest ranked visible view is used.
    // Match RetainDetail's threshold and deterministic tie break without sorting.
    private static int Winner(ReadOnlySpan<FaceViewCandidate> options)
    {
        var density = 0d;
        foreach (var option in options)
        {
            if (option.Cost > 0)
            {
                density = Math.Max(density, option.Density);
            }
        }

        var best = new FaceViewCandidate(-1, 0, 0);
        foreach (var option in options)
        {
            var eligible = option.Cost > 0 && option.Density >= density * .81;
            if (eligible && option.CompareTo(best) < 0)
            {
                best = option;
            }
        }

        return best.View;
    }
}
