using System.Buffers;
using System.Diagnostics;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Repair;

internal static class SurfaceHoleRepair
{
    public static int Fill(Surface mesh, double voxelSize, CancellationToken cancellation,
        Func<V3, bool>? supportsSurface = null, Func<SurfaceTriangle, bool>? acceptsTriangle = null, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        bool allowCurvedInference = false, Func<IReadOnlyList<int>, bool>? acceptsBoundary = null, bool allowIrregularInference = false,
        bool allowLargeInference = false, double maximumRadius = 0)
    {
        if (!double.IsFinite(maximumRadius) || maximumRadius < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRadius));
        }

        if (allowCurvedInference && acceptsTriangle == null)
        {
            throw new ArgumentException("Inferred patches require a visibility check.", nameof(acceptsTriangle));
        }

        if (allowLargeInference && !allowCurvedInference)
        {
            throw new ArgumentException("Large inferred patches require curved completion and a visibility check.", nameof(allowLargeInference));
        }

        var unverifiedIrregularInference = allowIrregularInference
            && (!allowCurvedInference || acceptsBoundary == null || acceptsTriangle == null);
        if (unverifiedIrregularInference)
        {
            throw new ArgumentException("Irregular inferred patches require boundary and interior evidence.", nameof(allowIrregularInference));
        }

        using var scratch = work?.CreateScope(preferResident: true);
        work = scratch;
        var reader = new SurfaceGeometryReader(mesh);
        var writer = new SurfaceGeometryWriter(mesh);
        var maximumLoop = supportsSurface != null || allowLargeInference ? 8192 : allowCurvedInference ? 1024 : 256;
        var edges = new BinaryHashIndex<SurfaceEdge, RepairEdge>(mesh.Faces.Count, new SurfaceEdgeRecordCodec(), new RepairEdgeRecordCodec(), work, cancellation, SurfaceEdgeHash.Bucket);
        IEnumerable<SurfaceBoundaryLoop> loops;
        HashSet<SurfaceBoundaryLoop>? exterior = null;
        if (allowLargeInference)
        {
            // Derive connected components during the batched halfedge scan.
            // The parent table is no longer needed once exteriors are known.
            using var components = work?.CreateScope(preferResident: true);
            using var buffer = components == null ? new PooledBuffer<int>(mesh.Vertices.Count, -1) : null;
            IList<int> parents = components?.Filled(mesh.Vertices.Count, -1, new IntRecordCodec(), cancellation) ?? buffer!;
            var boundaries = SurfaceBoundaryLoops.Find(mesh, cancellation, work, progress, edges, componentParents: parents).ToList();
            exterior = SurfaceExteriorBoundaries.Find(mesh, boundaries, cancellation, parents);
            loops = boundaries;
        }
        else
        {
            loops = SurfaceBoundaryLoops.Find(mesh, cancellation, work, progress, edges);
        }

        SurfaceTriangleIndex? index = null;
        var repaired = 0;
        var examined = 0;
        var unsupported = 0;
        var untriangulated = 0;
        var rejected = 0;
        var progressClock = Stopwatch.StartNew();
        var positions = ArrayPool<V3>.Shared.Rent(maximumLoop);
        try
        {
            foreach (var boundary in loops)
            {
                cancellation.ThrowIfCancellationRequested();
                if (examined == 0 || progressClock.ElapsedMilliseconds >= 125)
                {
                    progress?.Invoke(new OperationProgress("Hole repair", $"Examined {examined:N0} enclosed boundaries; closed {repaired:N0} holes.", examined, Unit: "boundaries"));
                    progressClock.Restart();
                }

                examined++;
                if (exterior?.Contains(boundary) == true)
                {
                    continue;
                }

                var loop = boundary.Vertices;
                if (loop.Count > maximumLoop)
                {
                    if (!allowLargeInference)
                    {
                        continue;
                    }

                    var expanded = ArrayPool<V3>.Shared.Rent(loop.Count);
                    ArrayPool<V3>.Shared.Return(positions);
                    maximumLoop = loop.Count;
                    positions = expanded;
                }

                if (acceptsBoundary != null && !acceptsBoundary(loop))
                {
                    continue;
                }

                loop.Reverse();
                var points = positions.AsSpan(0, loop.Count);
                for (var vertex = 0; vertex < loop.Count; vertex++)
                {
                    points[vertex] = reader.Vertex(loop[vertex]);
                }

                if (!SupportedLoop(points, boundary.AdjacentNormal, voxelSize, supportsSurface != null, allowCurvedInference, allowIrregularInference, allowLargeInference, maximumRadius,
                    out var patchNormal, out var requiresObservation))
                {
                    unsupported++;
                    continue;
                }

                var verifyObservation = requiresObservation && !allowCurvedInference;
                if (verifyObservation && supportsSurface == null)
                {
                    continue;
                }

                List<int[]>? patch;
                if (allowCurvedInference)
                {
                    // A planar ear order can cut through a curved cave wall even
                    // when its boundary projects to a simple polygon. Prefer the
                    // adjacent normals and intersection checks in the 3D order.
                    index ??= new SurfaceTriangleIndex(mesh, cancellation, work);
                    patch = CurvedHoleTriangulation.Fill(mesh, loop, edges, index, cancellation, work);
                    if (patch == null && allowLargeInference)
                    {
                        // Greedy ear selection can strand the final part of an
                        // irregular hole. Retry normal-first and shape-first
                        // orders before concluding that no valid patch exists.
                        foreach (var qualityWeight in new[] { 0.0, .1, 1.0 })
                        {
                            patch = CurvedHoleTriangulation.Fill(mesh, loop, edges, index, cancellation, work, qualityWeight);
                            if (patch != null)
                            {
                                break;
                            }
                        }
                    }

                    patch ??= Triangulate(loop, points, patchNormal, edges, cancellation);
                }
                else
                {
                    patch = Triangulate(loop, points, patchNormal, edges, cancellation);
                }

                if (patch == null && supportsSurface != null)
                {
                    index ??= new SurfaceTriangleIndex(mesh, cancellation, work);
                    patch = CurvedHoleTriangulation.Fill(mesh, loop, edges, index, cancellation, work);
                }

                if (patch == null)
                {
                    untriangulated++;
                    continue;
                }

                if (verifyObservation && !ObservedPatch(reader, patch, supportsSurface!, cancellation))
                {
                    rejected++;
                    continue;
                }

                if (acceptsTriangle != null)
                {
                    index ??= new SurfaceTriangleIndex(mesh, cancellation, work);
                    if (!AcceptedPatch(reader, patch, acceptsTriangle, index, cancellation))
                    {
                        rejected++;
                        continue;
                    }
                }

                repaired++;
                foreach (var face in patch)
                {
                    writer.AddFace(new SurfaceTriangleVertices(face[0], face[1], face[2]));
                }

                foreach (var face in patch)
                {
                    index?.Add(new SurfaceTriangle(reader.Vertex(face[0]), reader.Vertex(face[1]), reader.Vertex(face[2])));
                    for (var corner = 0; corner < 3; corner++)
                    {
                        var from = face[corner];
                        var to = face[(corner + 1) % 3];
                        var key = new SurfaceEdge(Math.Min(from, to), Math.Max(from, to));
                        edges[key] = edges.TryGetValue(key, out var existing)
                            ? existing with
                            {
                                Count = existing.Count + 1
                            }
                            : new RepairEdge(from, 1, -1);
                    }
                }
            }
        }
        finally
        {
            index?.Dispose();
            ArrayPool<V3>.Shared.Return(positions);
        }

        progress?.Invoke(new OperationProgress("Hole repair", $"Examined {examined:N0} enclosed boundaries; closed {repaired:N0} holes; left open {unsupported:N0} unsupported shapes, {untriangulated:N0} without a valid triangulation and {rejected:N0} patches rejected by evidence or intersection.", examined, examined, "boundaries"));
        return repaired;
    }

    private static bool AcceptedPatch(SurfaceGeometryReader reader, List<int[]> patch, Func<SurfaceTriangle, bool> acceptsTriangle,
        SurfaceTriangleIndex index, CancellationToken cancellation)
    {
        foreach (var face in patch)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = new SurfaceTriangle(reader.Vertex(face[0]),
                reader.Vertex(face[1]), reader.Vertex(face[2]));
            if (!acceptsTriangle(triangle) || index.Intersects(triangle))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SupportedLoop(ReadOnlySpan<V3> points, V3 adjacentNormal, double voxelSize,
        bool allowObservedCompletion, bool allowCurvedInference, bool allowIrregularInference, bool allowLargeInference, double maximumRadius, out V3 normal, out bool requiresObservation)
    {
        requiresObservation = false;
        var origin = points[0];
        var area = new V3();
        var centre = new V3();
        for (var index = 0; index < points.Length; index++)
        {
            var point = points[index];
            var next = points[(index + 1) % points.Length];
            area += (point - origin).Cross(next - origin);
            centre += point;
        }

        normal = area.Unit;
        centre /= points.Length;
        var minimumAlignment = allowIrregularInference ? .2 : .5;
        var rejectsOrientation = !allowLargeInference && normal.Dot(adjacentNormal) < minimumAlignment;
        if (area.Length < voxelSize * voxelSize * 1e-6 || rejectsOrientation)
        {
            return false;
        }

        var radius = 0d;
        foreach (var point in points)
        {
            radius = Math.Max(radius, (point - centre).Length);
        }

        if (maximumRadius > 0 && radius > maximumRadius)
        {
            return false;
        }

        if (allowCurvedInference && !allowLargeInference && radius > voxelSize * 24)
        {
            return false;
        }

        foreach (var point in points)
        {
            var deviation = Math.Abs((point - centre).Dot(normal));
            requiresObservation |= deviation > voxelSize * .75;
            var maximumDeviation = allowIrregularInference || allowLargeInference ? radius
                : allowCurvedInference ? Math.Min(voxelSize * 6, radius * .4)
                : allowObservedCompletion ? Math.Max(voxelSize * 4, radius * .4) : voxelSize * .75;
            if (deviation > maximumDeviation)
            {
                return false;
            }

            if (!allowObservedCompletion && !allowCurvedInference)
            {
                foreach (var other in points)
                {
                    if ((point - other).Length > voxelSize * 12)
                    {
                        return false;
                    }
                }
            }
        }

        requiresObservation |= radius > voxelSize * 6;

        return true;
    }

    private static bool ObservedPatch(SurfaceGeometryReader reader, List<int[]> patch, Func<V3, bool> supportsSurface, CancellationToken cancellation)
    {
        foreach (var face in patch)
        {
            cancellation.ThrowIfCancellationRequested();
            var a = reader.Vertex(face[0]);
            var b = reader.Vertex(face[1]);
            var c = reader.Vertex(face[2]);
            var observed = supportsSurface((a + b + c) / 3) && supportsSurface((a + b) * .5)
                && supportsSurface((b + c) * .5) && supportsSurface((c + a) * .5);
            if (!observed)
            {
                return false;
            }
        }

        return true;
    }

    private static List<int[]>? Triangulate(List<int> boundary, ReadOnlySpan<V3> points, V3 normal,
        BinaryHashIndex<SurfaceEdge, RepairEdge> edges, CancellationToken cancellation)
    {
        return PlanarEarTriangulation.Fill(boundary, points, normal, edges, cancellation);
    }

}
