using Echo.Texturing.Layout;
using Echo.Geometry;

namespace Echo.Texturing.Charts;

internal sealed class TextureChartMergeWorkspace
{
    private readonly Dictionary<TexturePatch, TextureChartPatchIndex> indices = [];

    public V3[] Points { get; private set; } = [];
    public int[] Sources { get; private set; } = [];
    public double[] Original { get; private set; } = [];
    public double[] Aligned { get; private set; } = [];
    public List<TextureChartTriangle> Triangles { get; } = [];
    public List<int> Faces { get; } = [];

    public void Prepare(int vertices, TexturePatch first, TexturePatch second)
    {
        if (Points.Length < vertices)
        {
            var capacity = Math.Max(vertices, Points.Length * 2);
            Points = new V3[capacity];
            Sources = new int[capacity];
            Original = new double[capacity * 2];
            Aligned = new double[capacity * 2];
        }

        Triangles.Clear();
        Faces.Clear();
        Faces.AddRange(first.Faces);
        Faces.AddRange(second.Faces);
    }

    public TextureChartPatchIndex Index(TextureChartGeometry geometry, TexturePatch patch)
    {
        if (!indices.TryGetValue(patch, out var index))
        {
            index = new TextureChartPatchIndex(geometry, patch);
            indices.Add(patch, index);
        }

        return index;
    }

    public void Release(TexturePatch first, TexturePatch second)
    {
        indices.Remove(first);
        indices.Remove(second);
    }
}
