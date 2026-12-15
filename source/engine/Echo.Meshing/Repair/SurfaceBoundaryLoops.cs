using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Topology;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Repair;

internal static class SurfaceBoundaryLoops
{
    public static IEnumerable<SurfaceBoundaryLoop> Find(Surface mesh, CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        BinaryHashIndex<SurfaceEdge, RepairEdge>? repairEdges = null, SurfaceTopologyReport? topology = null, IList<int>? componentParents = null)
    {
        using var scratch = work?.CreateScope(preferResident: true);
        work = scratch;
        var faceCount = mesh.Faces.Count;
        var reader = new SurfaceGeometryReader(mesh);
        var halfedgeCount = checked(faceCount * 3);
        using var twinsBuffer = work == null ? new PooledBuffer<int>(halfedgeCount, -1) : null;
        IList<int> twins = work?.Filled(halfedgeCount, -1, new IntRecordCodec()) ?? twinsBuffer!;
        var edges = repairEdges == null ? new BinaryHashIndex<SurfaceEdge, int>(faceCount, new SurfaceEdgeRecordCodec(), new IntRecordCodec(), work, cancellation) : null;
        using var faceBatch = new PooledBuffer<SurfaceTriangleVertices>(Math.Min(1024, faceCount));
        for (var first = 0; first < faceCount; first += faceBatch.Count)
        {
            var count = Math.Min(faceBatch.Count, faceCount - first);
            reader.ReadFaces(first, faceBatch.Span[..count]);
            for (var relative = 0; relative < count; relative++)
            {
                var index = first + relative;
                cancellation.ThrowIfCancellationRequested();
                if (index % 10000 == 0)
                {
                    progress?.Invoke(new OperationProgress("Boundary detection", "Finding open surface boundaries…", index, faceCount, "triangles"));
                }

                var face = faceBatch[relative];
                if (componentParents != null)
                {
                    SurfaceExteriorBoundaries.Connect(componentParents, face);
                }

                if (topology != null)
                {
                    var area = FaceNormal(reader, face).Length;
                    if (!double.IsFinite(area) || area <= 0)
                    {
                        topology.DegenerateFaces++;
                    }
                }

                for (var corner = 0; corner < 3; corner++)
                {
                    var from = face[corner];
                    var to = face[(corner + 1) % 3];
                    var key = new SurfaceEdge(Math.Min(from, to), Math.Max(from, to));
                    var slot = index * 3 + corner;
                    var other = -1;
                    bool found;
                    var opposite = false;
                    if (repairEdges != null)
                    {
                        found = repairEdges.AddOrUpdate(key, new RepairEdge(from, 1, slot),
                            static existing => existing with { Count = existing.Count + 1 }, out var existing);
                        other = existing.Halfedge;
                        opposite = existing.From == to;
                        // Only the first three occurrences change the topology counts.
                        // Count here to avoid rereading the entire paged edge index.
                        if (topology != null)
                        {
                            if (!found)
                            {
                                topology.BoundaryEdges++;
                            }
                            else if (existing.Count == 1)
                            {
                                topology.BoundaryEdges--;
                                if (existing.From == from)
                                {
                                    topology.WindingConflicts++;
                                }
                            }
                            else if (existing.Count == 2)
                            {
                                topology.NonManifoldEdges++;
                            }
                        }
                    }
                    else
                    {
                        found = edges!.TryGetValue(key, out other);
                        opposite = found && other >= 0 && reader.Face(other / 3)[other % 3] == to;
                        if (!found)
                        {
                            edges.Add(key, slot);
                        }
                    }

                    if (!found)
                    {
                        continue;
                    }
                    else if (other >= 0 && twins[other] == -1)
                    {
                        twins[slot] = opposite ? other : -2;
                        twins[other] = opposite ? slot : -2;
                    }
                    else
                    {
                        if (other >= 0)
                        {
                            if (twins[other] >= 0)
                            {
                                twins[twins[other]] = -2;
                            }

                            twins[other] = -2;
                        }

                        twins[slot] = -2;
                        if (repairEdges != null)
                        {
                            repairEdges[key] = repairEdges[key] with
                            {
                                Halfedge = -2
                            };
                        }
                        else
                        {
                            edges![key] = -2;
                        }
                    }
                }
            }
        }

        if (topology?.BoundaryEdges == 0)
        {
            yield break;
        }

        // Twin links are nonnegative. -1 is open, -2 is invalid. Once
        // scanned, an open halfedge can store its own visited marker.
        const int visited = -3;
        for (var start = 0; start < twins.Count; start++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (twins[start] != -1)
            {
                continue;
            }

            var boundary = new List<int>();
            var current = start;
            do
            {
                twins[current] = visited;
                boundary.Add(current);
                current = Next(current);
                var steps = 0;
                while (twins[current] >= 0 && steps++ < twins.Count)
                {
                    current = Next(twins[current]);
                }

                if (twins[current] != -1 || steps >= twins.Count)
                {
                    break;
                }
            }
            while (current != start);
            if (current != start)
            {
                continue;
            }

            // Follow face fans at a pinched vertex instead of abandoning the
            // entire boundary. Split repeated vertices into simple cycles.
            var positions = new Dictionary<int, int>();
            var path = new List<int>();
            for (var boundaryIndex = 0; boundaryIndex <= boundary.Count; boundaryIndex++)
            {
                var halfedge = boundaryIndex == boundary.Count ? start : boundary[boundaryIndex];
                var vertex = reader.Face(halfedge / 3)[halfedge % 3];
                if (positions.TryGetValue(vertex, out var first))
                {
                    var cycleCount = path.Count - first;
                    if (cycleCount >= 3)
                    {
                        var normal = new V3();
                        var vertices = new List<int>(cycleCount);
                        for (var index = first; index < path.Count; index++)
                        {
                            var edge = path[index];
                            var face = reader.Face(edge / 3);
                            normal += FaceNormal(reader, face).Unit;
                            vertices.Add(face[edge % 3]);
                        }

                        yield return new SurfaceBoundaryLoop
                        {
                            Vertices = vertices,
                            AdjacentNormal = normal.Unit
                        };
                    }

                    for (var index = first; index < path.Count; index++)
                    {
                        var edge = path[index];
                        positions.Remove(reader.Face(edge / 3)[edge % 3]);
                    }

                    path.RemoveRange(first, path.Count - first);
                }

                positions[vertex] = path.Count;
                path.Add(halfedge);
            }
        }

    }

    internal static V3 FaceNormal(SurfaceGeometryReader reader, SurfaceTriangleVertices face)
    {
        var a = reader.Vertex(face.A);
        return (reader.Vertex(face.B) - a).Cross(reader.Vertex(face.C) - a);
    }

    private static int Next(int halfedge) => halfedge / 3 * 3 + (halfedge + 1) % 3;
}
