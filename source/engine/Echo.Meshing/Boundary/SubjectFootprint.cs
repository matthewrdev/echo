using Echo.Geometry;

namespace Echo.Meshing.Boundary;

internal readonly record struct SubjectFootprint(V3 Centre, V3 Direction, double Width, double Density, double Incidence);
