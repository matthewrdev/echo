using Echo.Geometry;

namespace Echo.Texturing.Charts;

internal static class TextureChartCutter
{
    public static TextureChartMesh? Cut(TextureChartMesh chart, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (chart.Triangles.Count == 0)
        {
            return null;
        }

        var links = Connections(chart, cancellation);
        if (links == null)
        {
            return null;
        }

        if (chart.Adaptive && chart.Boundary.Length == 0)
        {
            var separated = Open(chart, links.Values, new HashSet<TextureEdge>(), cancellation);
            if (separated != null && separated.Boundary.Length > 0)
            {
                return separated;
            }
        }

        // Prefer seams along a shortest-path tree. Keeping a complementary dual
        // spanning tree opens handles without disconnecting the face domain.
        var paths = TextureChartPathFinder.Find(chart, [chart.Boundary.FirstOrDefault()], cancellation);
        var parents = paths.Parents;
        var primal = Enumerable.Range(0, parents.Length).Where(vertex => parents[vertex] >= 0)
            .Select(vertex => Edge(vertex, parents[vertex])).ToHashSet();
        var faces = new TextureChartUnion(chart.Triangles.Count);
        var cuts = new HashSet<TextureEdge>();
        foreach (var link in links.Values.Where(link => link.SecondFace >= 0)
            .OrderBy(link => primal.Contains(link.Edge))
            .ThenByDescending(link => paths.Distances[link.Edge.A] + paths.Distances[link.Edge.B]
                + (chart.Points[link.Edge.A] - chart.Points[link.Edge.B]).Length)
            .ThenBy(link => link.Edge.A).ThenBy(link => link.Edge.B))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!faces.Join(link.FirstFace, link.SecondFace))
            {
                cuts.Add(link.Edge);
            }
        }

        if (Enumerable.Range(0, chart.Triangles.Count).Any(face => faces.Find(face) != faces.Find(0)))
        {
            return null;
        }

        Prune(chart.Points.Length, links.Values, cuts, cancellation);
        if (cuts.Count == 0)
        {
            return null;
        }

        return Open(chart, links.Values, cuts, cancellation);
    }

    public static TextureChartMesh? CutDistortion(TextureChartMesh chart, double[]? coordinates, CancellationToken cancellation)
    {
        if (coordinates == null || chart.BoundaryLoops.Length != 1)
        {
            return null;
        }

        var links = Connections(chart, cancellation);
        if (links == null)
        {
            return null;
        }

        var parents = TextureChartPathFinder.Find(chart, chart.Boundary, cancellation).Parents;
        var scores = TextureChartDistortion.Measure(chart, coordinates, cancellation);
        var target = -1;
        var worst = 1d;
        for (var face = 0; face < scores.Length; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (scores[face] <= worst)
            {
                continue;
            }

            var interior = -1;
            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = chart.Triangles[face][corner];
                if (parents[vertex] >= 0)
                {
                    interior = vertex;
                    break;
                }
            }
            if (interior >= 0)
            {
                target = interior;
                worst = scores[face];
            }
        }

        if (target < 0)
        {
            return null;
        }

        // A slit from the existing boundary to an interior distortion opens a
        // dart while keeping all faces in one connected chart.
        var cuts = new HashSet<TextureEdge>();
        while (parents[target] >= 0)
        {
            cuts.Add(Edge(target, parents[target]));
            target = parents[target];
        }

        return Open(chart, links.Values, cuts, cancellation);
    }

    private static TextureEdge Edge(int first, int second) => new(Math.Min(first, second), Math.Max(first, second));

    private static TextureChartMesh? Open(TextureChartMesh chart, IEnumerable<TextureChartLink> links,
        HashSet<TextureEdge> cuts, CancellationToken cancellation)
    {
        var corners = new TextureChartUnion(chart.Triangles.Count * 3);
        foreach (var link in links)
        {
            cancellation.ThrowIfCancellationRequested();
            if (link.SecondFace < 0 || cuts.Contains(link.Edge))
            {
                continue;
            }

            corners.Join(link.FirstFace * 3 + link.FirstCorner, link.SecondFace * 3 + (link.SecondCorner + 1) % 3);
            corners.Join(link.FirstFace * 3 + (link.FirstCorner + 1) % 3, link.SecondFace * 3 + link.SecondCorner);
        }

        var vertices = new Dictionary<int, int>();
        var points = new List<V3>();
        var sources = new List<int>();
        var triangles = new List<TextureChartTriangle>(chart.Triangles.Count);
        for (var face = 0; face < chart.Triangles.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = new TextureChartTriangle();
            for (var corner = 0; corner < 3; corner++)
            {
                var root = corners.Find(face * 3 + corner);
                if (!vertices.TryGetValue(root, out var vertex))
                {
                    vertex = points.Count;
                    vertices.Add(root, vertex);
                    var original = chart.Triangles[face][corner];
                    points.Add(chart.Points[original]);
                    sources.Add(chart.SourceVertices[original]);
                }

                triangle[corner] = vertex;
            }

            triangles.Add(triangle);
        }

        var result = new TextureChartMesh(points.ToArray(), triangles, sources, chart.Area) { Adaptive = chart.Adaptive };
        return result.BoundaryLoops.Length == 1 ? result : null;
    }

    private static Dictionary<TextureEdge, TextureChartLink>? Connections(TextureChartMesh chart, CancellationToken cancellation)
    {
        var links = new Dictionary<TextureEdge, TextureChartLink>();
        for (var face = 0; face < chart.Triangles.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = chart.Triangles[face];
            for (var corner = 0; corner < 3; corner++)
            {
                var a = triangle[corner];
                var b = triangle[(corner + 1) % 3];
                var edge = new TextureEdge(Math.Min(a, b), Math.Max(a, b));
                if (links.TryGetValue(edge, out var previous))
                {
                    if (previous.SecondFace >= 0 || chart.Triangles[previous.FirstFace][previous.FirstCorner] != b)
                    {
                        return null;
                    }

                    links[edge] = previous with
                    {
                        SecondFace = face,
                        SecondCorner = corner
                    };
                }
                else
                {
                    links.Add(edge, new TextureChartLink(edge, face, corner, -1, -1));
                }
            }
        }

        return links;
    }

    private static void Prune(int vertices, IEnumerable<TextureChartLink> links, HashSet<TextureEdge> cuts, CancellationToken cancellation)
    {
        var boundary = new bool[vertices];
        foreach (var link in links.Where(link => link.SecondFace < 0))
        {
            boundary[link.Edge.A] = true;
            boundary[link.Edge.B] = true;
        }

        var adjacency = Enumerable.Range(0, vertices).Select(_ => new List<TextureEdge>()).ToArray();
        var degrees = new int[vertices];
        foreach (var edge in cuts)
        {
            adjacency[edge.A].Add(edge);
            adjacency[edge.B].Add(edge);
            degrees[edge.A]++;
            degrees[edge.B]++;
        }

        var closed = !boundary.Any(value => value);
        var pending = new Queue<int>(Enumerable.Range(0, vertices).Where(vertex => degrees[vertex] == 1 && !boundary[vertex]));
        while (pending.TryDequeue(out var vertex))
        {
            cancellation.ThrowIfCancellationRequested();
            if (degrees[vertex] != 1 || (closed && cuts.Count <= 2))
            {
                continue;
            }

            foreach (var edge in adjacency[vertex])
            {
                if (!cuts.Remove(edge))
                {
                    continue;
                }

                var other = edge.A == vertex ? edge.B : edge.A;
                degrees[vertex]--;
                degrees[other]--;
                if (degrees[other] == 1 && !boundary[other])
                {
                    pending.Enqueue(other);
                }
            }
        }
    }
}
