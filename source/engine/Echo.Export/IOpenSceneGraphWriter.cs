using Echo.Models;

namespace Echo.Export;

public interface IOpenSceneGraphWriter
{
    void Write(string path, OpenSceneGraphNode root);
    void WriteMesh(string path, Surface surface, IList<double[]> uvs);
}
