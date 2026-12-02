using Echo.Models;

namespace Echo.Export;

public sealed class OpenSceneGraphWriter : IOpenSceneGraphWriter
{
    public void Write(string path, OpenSceneGraphNode root)
    {
        using var writer = File.CreateText(path);
        writer.WriteLine("#Ascii Scene");
        WriteNode(writer, root);
    }

    public void WriteMesh(string path, Surface surface, IList<double[]> uvs)
    {
        if (uvs.Count != surface.Vertices.Count)
        {
            throw new EchoException("Invalid mesh/UV data.");
        }

        using var writer = File.CreateText(path);
        writer.WriteLine("#Ascii Scene");
        writer.WriteLine("Geode {");
        writer.WriteLine("StateSet {");
        writer.WriteLine("GL_LIGHTING OFF");
        writer.WriteLine("textureUnit 0 {");
        writer.WriteLine("GL_TEXTURE_2D ON");
        writer.WriteLine("Texture2D { file \"atlas.jpg\" }");
        writer.WriteLine("}");
        writer.WriteLine("}");
        writer.WriteLine("num_drawables 1");
        writer.WriteLine("Geometry {");
        writer.WriteLine("PrimitiveSets 1 {");
        writer.WriteLine(FormattableString.Invariant($"DrawElementsUInt TRIANGLES {surface.Faces.Count * 3L} {{"));
        foreach (var face in surface.Faces)
        {
            writer.WriteLine(FormattableString.Invariant($"{face[0]} {face[1]} {face[2]}"));
        }

        writer.WriteLine("}");
        writer.WriteLine("}");
        writer.WriteLine(FormattableString.Invariant($"VertexArray Vec3Array {surface.Vertices.Count} {{"));
        foreach (var vertex in surface.Vertices)
        {
            writer.WriteLine(FormattableString.Invariant($"{vertex[0]:R} {vertex[1]:R} {vertex[2]:R}"));
        }

        writer.WriteLine("}");
        writer.WriteLine("ColorBinding OVERALL");
        writer.WriteLine("ColorArray Vec4Array 1 { 1 1 1 1 }");
        writer.WriteLine(FormattableString.Invariant($"TexCoordArray 0 Vec2Array {uvs.Count} {{"));
        foreach (var uv in uvs)
        {
            writer.WriteLine(FormattableString.Invariant($"{uv[0]:R} {1 - uv[1]:R}"));
        }

        writer.WriteLine("}");
        writer.WriteLine("}");
        writer.WriteLine("}");
    }

    private void WriteNode(TextWriter writer, OpenSceneGraphNode node)
    {
        if (node.Children.Count == 0)
        {
            WriteAsset(writer, node.Asset);
            return;
        }

        var minimum = node.Bounds[0];
        var maximum = node.Bounds[1];
        var radius = Math.Sqrt(Enumerable.Range(0, 3).Sum(axis => Math.Pow(maximum[axis] - minimum[axis], 2))) / 2;
        writer.WriteLine("LOD {");
        writer.WriteLine(FormattableString.Invariant($"Center {(minimum[0] + maximum[0]) / 2:R} {(minimum[1] + maximum[1]) / 2:R} {(minimum[2] + maximum[2]) / 2:R}"));
        writer.WriteLine(FormattableString.Invariant($"Radius {radius:R}"));
        writer.WriteLine("RangeMode PIXEL_SIZE_ON_SCREEN");
        writer.WriteLine("RangeList 2 { 0 512 512 3.4028234e+38 }");
        writer.WriteLine("num_children 2");
        WriteAsset(writer, node.Asset);
        writer.WriteLine("Group {");
        writer.WriteLine(FormattableString.Invariant($"num_children {node.Children.Count}"));
        foreach (var child in node.Children)
        {
            WriteNode(writer, child);
        }

        writer.WriteLine("}");
        writer.WriteLine("}");
    }

    private void WriteAsset(TextWriter writer, string asset)
    {
        var unsafePath = Path.IsPathRooted(asset) || asset.Contains('"') || asset.Contains('\\')
            || asset.Split('/').Any(part => part is ".." or ".") || asset.Any(char.IsControl);
        if (unsafePath)
        {
            throw new ArgumentException("Scene graph assets must use relative package paths.", nameof(asset));
        }

        writer.WriteLine("ProxyNode {");
        writer.WriteLine("ExtRefMode LOAD_IMMEDIATELY");
        writer.WriteLine($"FileNameList 1 {{ \"{asset}\" }}");
        writer.WriteLine("num_children 0");
        writer.WriteLine("}");
    }
}
