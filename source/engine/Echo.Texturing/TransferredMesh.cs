using Echo.Models;

namespace Echo.Texturing;

public sealed record TransferredMesh(Surface Mesh, IList<double[]> Uvs, byte[] Atlas);
