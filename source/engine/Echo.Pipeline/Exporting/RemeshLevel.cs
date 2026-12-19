namespace Echo.Pipeline.Exporting;

public sealed record RemeshLevel(string Name, int Triangles, int TextureSize, int PositionBits = 0, bool ExactPositions = false);
