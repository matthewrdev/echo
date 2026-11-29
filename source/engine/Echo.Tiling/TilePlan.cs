namespace Echo.Tiling;

internal sealed class TilePlan
{
    public TilePlan(string id, int level, List<int> faces)
    {
        Id = id;
        Level = level;
        Faces = faces;
    }

    public string Id
    {
        get;
    }
    public int Level
    {
        get;
    }
    public List<int> Faces
    {
        get;
    }
    public List<TilePlan> Children { get; } = [];
    public int TriangleBudget
    {
        get; set;
    }
    public long Remainder
    {
        get; set;
    }
    public int MaximumBudget => Children.Count == 0 ? Faces.Count : Children.Sum(child => child.TriangleBudget);
}
