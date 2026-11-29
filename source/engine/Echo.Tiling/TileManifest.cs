namespace Echo.Tiling;

public sealed record TileManifest(int Version, string Name, string Up, string RunId, TileNode Root);
