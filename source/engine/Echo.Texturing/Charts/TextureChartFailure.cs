namespace Echo.Texturing.Charts;

public enum TextureChartFailure
{
    None,
    Topology,
    Solver,
    NonFinite,
    Foldover,
    DegenerateGeometry,
    SevereDistortion,
    Distortion,
    BoundaryOverlap
}
