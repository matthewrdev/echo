namespace Echo.Export;

public sealed record OpenSceneGraphNode(string Name, string Asset, double[][] Bounds,
    IReadOnlyList<OpenSceneGraphNode> Children);
