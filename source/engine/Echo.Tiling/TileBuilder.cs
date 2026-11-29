using Echo.Models;
using Echo.Simplification;
using Echo.Storage.Resources;

namespace Echo.Tiling;

public sealed class TileBuilder : ITileBuilder
{
    private readonly IEdgeCollapse simplifier;

    public TileBuilder(IEdgeCollapse simplifier)
    {
        this.simplifier = simplifier;
    }

    public TileNode Build(Surface source, IReadOnlyList<int> levelBudgets, Action<string, Surface> save,
        CancellationToken cancellation, WorkBuffers? work = null)
    {
        var validLevels = levelBudgets.Count is >= 2 and <= 5 && levelBudgets.All(budget => budget > 0);
        if (!validLevels || source.Faces.Count == 0)
        {
            throw new EchoException("Tile processing requires a nonempty surface and two to five positive scene-wide level budgets.", 2);
        }

        for (var level = 1; level < levelBudgets.Count; level++)
        {
            if (levelBudgets[level] < levelBudgets[level - 1])
            {
                throw new EchoException("LOD triangle budgets must increase or stay equal toward the finest level.", 2);
            }
        }

        var bounds = TileGeometry.Bounds(source);
        var region = new TileRegion(bounds[0][0], bounds[0][1], bounds[1][0], bounds[1][1]);
        var levels = Enumerable.Range(0, levelBudgets.Count).Select(_ => new List<TilePlan>()).ToArray();
        var root = Plan(source, Enumerable.Range(0, source.Faces.Count).ToList(), region, "root", 0, levels, cancellation);
        // Allocate from fine to coarse. A parent cannot consume more than its
        // children's combined allowance, so mixed viewer cuts remain bounded too.
        for (var level = levels.Length - 1; level >= 0; level--)
        {
            TileBudgetAllocator.Allocate(levels[level], levelBudgets[level], level);
        }

        return BuildNode(source, root, save, cancellation, work);
    }

    private TilePlan Plan(Surface source, List<int> faces, TileRegion region, string id, int level,
        IReadOnlyList<List<TilePlan>> levels, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var tile = new TilePlan(id, level, faces);
        levels[level].Add(tile);
        if (level + 1 == levels.Count)
        {
            return tile;
        }

        List<int>[] quadrants = [[], [], [], []];
        foreach (var face in faces)
        {
            cancellation.ThrowIfCancellationRequested();
            quadrants[TileGeometry.Quadrant(source, face, region)].Add(face);
        }

        for (var index = 0; index < quadrants.Length; index++)
        {
            if (quadrants[index].Count > 0)
            {
                tile.Children.Add(Plan(source, quadrants[index], region.Child(index), id + "-" + index,
                    level + 1, levels, cancellation));
            }
        }

        return tile;
    }

    private TileNode BuildNode(Surface source, TilePlan tile, Action<string, Surface> save,
        CancellationToken cancellation, WorkBuffers? work)
    {
        cancellation.ThrowIfCancellationRequested();
        var patch = TileGeometry.Extract(source, tile.Faces);
        var bounds = TileGeometry.Bounds(patch);
        int triangles;
        using (var tileWork = work?.CreateScope())
        {
            var mesh = simplifier.ReduceWithLockedVertices(patch, tile.TriangleBudget,
                TileGeometry.BoundaryVertices(patch), cancellation, tileWork);
            triangles = mesh.Faces.Count;
            if (triangles > tile.TriangleBudget)
            {
                throw new EchoException($"LOD level {tile.Level}, tile {tile.Id}, cannot fit its share of the scene-wide triangle budget while preserving topology and tile boundaries: {triangles:N0} triangles remain, budget {tile.TriangleBudget:N0}. Increase that level's budget or reduce subdivision depth.", 5);
            }

            save(tile.Id, mesh);
        }

        var children = tile.Children.Select(child => BuildNode(source, child, save, cancellation, work)).ToArray();
        var span = Math.Max(bounds[1][0] - bounds[0][0], bounds[1][1] - bounds[0][1]);
        var error = children.Length == 0 ? 0 : Math.Max(span / 128, children.Max(child => child.Error) * 1.05);
        return new TileNode(tile.Id, tile.Id + ".glb", bounds, error, triangles, 0, children, TriangleBudget: tile.TriangleBudget);
    }
}
