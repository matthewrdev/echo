using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

internal sealed class CanopyVertexClusters
{
    private readonly SurfaceGeometryReader reader;
    private readonly CanopyVertexCell?[] cells;
    private readonly int[] canonical;
    private readonly bool[] vegetation;

    public int RejectedCells
    {
        get; private set;
    }
    public bool HasPhotographSeams
    {
        get
        {
            for (var vertex = 0; vertex < canonical.Length; vertex++)
            {
                if (canonical[vertex] != vertex && IsVegetation(vertex))
                {
                    return true;
                }
            }

            return false;
        }
    }
    public bool HasChanges
    {
        get
        {
            foreach (var cell in cells)
            {
                if (cell is { Rejected: false, Adjusted: true })
                {
                    return true;
                }
            }

            return false;
        }
    }

    public CanopyVertexClusters(Surface surface, IReadOnlyList<bool> vegetation, double cellSize, CancellationToken cancellation)
    {
        reader = new SurfaceGeometryReader(surface);
        cells = new CanopyVertexCell?[surface.Vertices.Count];
        canonical = new int[cells.Length];
        this.vegetation = new bool[cells.Length];
        using var locked = new PooledBuffer<bool>(cells.Length);
        var identities = new Dictionary<V3, int>();
        for (var vertex = 0; vertex < cells.Length; vertex++)
        {
            cancellation.ThrowIfCancellationRequested();
            var point = reader.Vertex(vertex);
            if (!identities.TryGetValue(point, out var identity))
            {
                identity = vertex;
                identities.Add(point, identity);
                this.vegetation[identity] = true;
            }

            canonical[vertex] = identity;
            this.vegetation[identity] &= vegetation[vertex];
        }

        for (var index = 0; index < surface.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            var plant = IsVegetation(face.A) && IsVegetation(face.B) && IsVegetation(face.C);
            if (!plant)
            {
                for (var corner = 0; corner < 3; corner++)
                {
                    locked[canonical[face[corner]]] = true;
                }
            }
        }

        var origin = reader.Vertex(0) - new V3(cellSize * .5, cellSize * .5, cellSize * .5);
        var grid = new Dictionary<V3, CanopyVertexCell>();
        for (var vertex = 0; vertex < cells.Length; vertex++)
        {
            cancellation.ThrowIfCancellationRequested();
            var protectedVertex = locked[vertex] || !this.vegetation[vertex] || canonical[vertex] != vertex;
            if (protectedVertex)
            {
                continue;
            }

            var point = reader.Vertex(vertex);
            var relative = (point - origin) / cellSize;
            var key = new V3(Math.Floor(relative.X), Math.Floor(relative.Y), Math.Floor(relative.Z));
            if (!grid.TryGetValue(key, out var cell))
            {
                cell = new CanopyVertexCell(vertex, point);
                grid.Add(key, cell);
            }

            cell.Add(point);
            cells[vertex] = cell;
        }

        CanopySurfaceFairing.Flatten(grid, cellSize, cancellation);
        var flattened = new Dictionary<V3, CanopyVertexCell>();
        for (var vertex = 0; vertex < cells.Length; vertex++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (cells[vertex] is not { } original)
            {
                continue;
            }

            // Recluster the flattened positions: separate sheets can now
            // share the same canopy cell even if their original heights did not.
            var point = original.Position;
            var relative = (point - origin) / cellSize;
            var key = new V3(Math.Floor(relative.X), Math.Floor(relative.Y), Math.Floor(relative.Z));
            if (!flattened.TryGetValue(key, out var cell))
            {
                cell = new CanopyVertexCell(vertex, reader.Vertex(vertex));
                flattened.Add(key, cell);
            }

            cell.Add(reader.Vertex(vertex), point);
            cells[vertex] = cell;
        }

        for (var vertex = 0; vertex < cells.Length; vertex++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Changed(vertex) && (Position(vertex) - reader.Vertex(vertex)).Length > cellSize * Math.Sqrt(3))
            {
                Reject(vertex);
            }
        }
    }

    public bool IsVegetation(int vertex) => vegetation[canonical[vertex]];

    public bool Merged(int vertex) => canonical[vertex] == vertex && Map(vertex) != vertex;

    public int Map(int vertex) => cells[canonical[vertex]] is { Rejected: false, Adjusted: true } cell ? cell.Representative : canonical[vertex];

    public V3 Position(int vertex) => cells[canonical[vertex]] is { Rejected: false, Adjusted: true } cell ? cell.Position : reader.Vertex(vertex);

    public bool Changed(int vertex) => cells[canonical[vertex]] is { Rejected: false, Adjusted: true };

    public bool Changed(SurfaceTriangleVertices face) => Changed(face.A) || Changed(face.B) || Changed(face.C);

    public SurfaceTriangleVertices Map(SurfaceTriangleVertices face) => new(Map(face.A), Map(face.B), Map(face.C));

    public SurfaceTriangle Triangle(SurfaceTriangleVertices face) => new(Position(face.A), Position(face.B), Position(face.C));

    public void Reject(int vertex)
    {
        if (cells[canonical[vertex]] is { Rejected: false, Adjusted: true } cell)
        {
            cell.Rejected = true;
            RejectedCells++;
        }
    }

    public void RejectAll()
    {
        for (var vertex = 0; vertex < cells.Length; vertex++)
        {
            Reject(vertex);
        }
    }
}
