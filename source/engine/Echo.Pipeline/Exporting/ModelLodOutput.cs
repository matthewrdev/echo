namespace Echo.Pipeline.Exporting;

public sealed record ModelLodOutput(int Level, int TriangleBudget, int Triangles, string Uri, long Bytes);
