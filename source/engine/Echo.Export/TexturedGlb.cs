using Echo.Models;

namespace Echo.Export;

public sealed record TexturedGlb(Surface Mesh, IList<double[]> Uvs, byte[] Atlas);
