using Echo.Models;

namespace Echo.Export;

public interface IGlbWriter
{
    void Write(string output, Surface mesh, IList<double[]> uvs, byte[] texture);
    void Write(string output, Surface mesh, IList<double[]> uvs, Stream texture);
    object Inspect(string path);

    /// <summary>Whether a saved GLB already has the vertex normals and unlit material of current exports.</summary>
    bool HasCurrentProfile(string path);
}
