using Echo.Geometry;

namespace Echo.Meshing.Repair;

internal sealed class CanopyVertexCell
{
    private V3 approximationSum;
    public int Representative
    {
        get;
    }
    public V3 Origin
    {
        get;
    }
    public V3 OffsetSum
    {
        get; private set;
    }
    public int Count
    {
        get; private set;
    }
    public bool Rejected
    {
        get; set;
    }
    public V3 OriginalPosition => Origin + OffsetSum / Count;
    public V3 Position => Origin + approximationSum / Count;
    public bool Adjusted => Count > 1 || (Position - OriginalPosition).Length > 1e-12;

    public CanopyVertexCell(int representative, V3 origin)
    {
        Representative = representative;
        Origin = origin;
    }

    public void Add(V3 point, V3? approximation = null)
    {
        OffsetSum += point - Origin;
        approximationSum += (approximation ?? point) - Origin;
        Count++;
    }

    public void Approximate(V3 position) => approximationSum = (position - Origin) * Count;
}
