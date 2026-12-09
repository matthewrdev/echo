namespace Echo.Models;

/// <summary>
/// Sparse grid of photograph semantics carried by dense-cloud points. Each point is labelled
/// from the very pixel that measured it, so the evidence needs no occlusion test; a cell keeps
/// the mean vegetation and rock probability of the points that fall inside it.
/// </summary>
public sealed class CloudSemanticGrid
{
    public double CellSize
    {
        get; set;
    }

    /// <summary>Packed cell coordinates in ascending order.</summary>
    public long[] Keys { get; set; } = [];

    public int[] Counts { get; set; } = [];

    public float[] Vegetation { get; set; } = [];

    public float[] Rock { get; set; } = [];

    /// <summary>True where points from at least two different photographs agree on the cell.</summary>
    public bool[] MultipleViews { get; set; } = [];
}
