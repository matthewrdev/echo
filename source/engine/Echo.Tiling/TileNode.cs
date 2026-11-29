namespace Echo.Tiling;

public sealed record TileNode(string Id, string Uri, double[][] Bounds, double Error,
    int Triangles, long Bytes, IReadOnlyList<TileNode> Children, int? PhotographicTextureSize = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? TriangleBudget = null);
