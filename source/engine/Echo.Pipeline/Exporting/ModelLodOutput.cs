namespace Echo.Pipeline.Exporting;

public sealed record ModelLodOutput(int Level, int TriangleBudget, int Triangles, string Uri, long Bytes)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PositionBits
    {
        get;
        init;
    }
}
