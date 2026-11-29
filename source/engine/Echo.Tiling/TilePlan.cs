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
    public int Index
    {
        get; set;
    }
    public long Remainder
    {
        get; set;
    }
    public int MaximumBudget
    {
        get
        {
            if (Children.Count == 0)
            {
                return Faces.Count;
            }

            var total = 0;
            foreach (var child in Children)
            {
                total = checked(total + child.TriangleBudget);
            }

            return total;
        }
    }
}
