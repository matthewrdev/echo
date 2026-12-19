using System.Globalization;
using System.Text;
using Echo.Models;
using SkiaSharp;

namespace Echo.Export;

internal static class MeshFileImport
{
    public static byte[] Colour(double[]? values = null)
    {
        values ??= [1, 1, 1, 1];
        byte Channel(int i) => (byte)Math.Round(255 * Math.Pow(Math.Clamp(values[i], 0, 1), 1 / 2.2));
        using var image = new SKBitmap(16, 16);
        image.Erase(new SKColor(Channel(0), Channel(1), Channel(2), values.Length > 3 ? (byte)(255 * Math.Clamp(values[3], 0, 1)) : (byte)255));
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static string[] Fields(string line) =>
        line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static double Number(string value)
    {
        var number = double.Parse(value, CultureInfo.InvariantCulture);
        return float.IsFinite((float)number) ? number : throw new EchoException("Invalid mesh coordinate.", 2);
    }

    private static int Index(string value, int count)
    {
        var index = int.Parse(value, CultureInfo.InvariantCulture);
        return index < 0 ? count + index : index - 1;
    }

    private static string Companion(string path, string name)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var file = Path.GetFullPath(name, folder);
        if (!file.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new EchoException("Expected a companion file inside the mesh directory.", 2);
        }

        return file;
    }

    private static void Materials(string path, Dictionary<string, byte[]> images)
    {
        var name = "";
        foreach (var line in File.ReadLines(path))
        {
            var values = Fields(line);
            if (values.Length < 2)
            {
                continue;
            }

            switch (values[0])
            {
                case "newmtl":
                    name = string.Join(' ', values.Skip(1));
                    break;
                case "map_Kd":
                    images[name] = File.ReadAllBytes(Companion(path, string.Join(' ', values.Skip(1))));
                    break;
                case "Kd":
                    images.TryAdd(name, Colour(values.Skip(1).Take(3).Select(Number).ToArray()));
                    break;
            }
        }
    }

    public static TexturedGlb Obj(string path, int size)
    {
        var vertices = new List<double[]>();
        var uvs = new List<double[]>();
        var images = new Dictionary<string, byte[]>();
        var parts = new Dictionary<string, AtlasPart>();
        var maps = new Dictionary<string, Dictionary<long, int>>();
        var material = "";
        foreach (var line in File.ReadLines(path))
        {
            var fields = Fields(line);
            if (fields.Length < 2)
            {
                continue;
            }

            switch (fields[0])
            {
                case "mtllib":
                    Materials(Companion(path, string.Join(' ', fields.Skip(1))), images);
                    break;
                case "usemtl":
                    material = string.Join(' ', fields.Skip(1));
                    break;
                case "v":
                    vertices.Add([Number(fields[1]), Number(fields[2]), Number(fields[3])]);
                    break;
                case "vt":
                    uvs.Add([Number(fields[1]), 1 - Number(fields[2])]);
                    break;
                case "f":
                    if (!parts.TryGetValue(material, out var part))
                    {
                        part = new AtlasPart { Image = images.GetValueOrDefault(material) ?? Colour() };
                        parts.Add(material, part);
                        maps.Add(material, []);
                    }

                    var face = new int[fields.Length - 1];
                    for (var i = 0; i < face.Length; i++)
                    {
                        var corner = fields[i + 1].Split('/');
                        var vertex = Index(corner[0], vertices.Count);
                        var uv = corner.Length > 1 && corner[1] != "" ? Index(corner[1], uvs.Count) : -1;
                        var key = ((long)vertex << 32) | (uint)uv;
                        if (!maps[material].TryGetValue(key, out var index))
                        {
                            index = part.Mesh.Vertices.Count;
                            maps[material].Add(key, index);
                            part.Mesh.Vertices.Add(vertices[vertex]);
                            part.Uvs.Add(uv == -1 ? [.5, .5] : uvs[uv]);
                        }

                        face[i] = index;
                    }

                    AddPolygon(part, face);
                    break;
            }
        }

        return AtlasPacking.Combine(parts.Values.ToList(), size);
    }

    private static void AddPolygon(AtlasPart part, int[] face)
    {
        if (face.Length < 3 || face.Any(i => (uint)i >= part.Mesh.Vertices.Count))
        {
            throw new EchoException("Invalid polygon indices.", 2);
        }

        for (var i = 2; i < face.Length; i++)
        {
            part.Mesh.Faces.Add([face[0], face[i - 1], face[i]]);
        }
    }

    private static string Line(BinaryReader reader)
    {
        var text = new StringBuilder();
        while (text.Length < 1_048_576)
        {
            var value = reader.ReadByte();
            if (value == 10)
            {
                return text.ToString().Trim();
            }

            text.Append((char)value);
        }

        throw new EchoException("Excessive PLY row length.", 2);
    }

    private static double Scalar(BinaryReader reader, string type) => type switch
    {
        "float" or "float32" => reader.ReadSingle(),
        "double" or "float64" => reader.ReadDouble(),
        "uchar" or "uint8" => reader.ReadByte(),
        "char" or "int8" => reader.ReadSByte(),
        "ushort" or "uint16" => reader.ReadUInt16(),
        "short" or "int16" => reader.ReadInt16(),
        "uint" or "uint32" => reader.ReadUInt32(),
        "int" or "int32" => reader.ReadInt32(),
        _ => throw new EchoException("Unsupported PLY property type.", 2)
    };

    public static TexturedGlb Ply(string path, int size)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        if (Line(reader) != "ply")
        {
            throw new EchoException("Expected PLY.", 2);
        }

        var binary = Line(reader) switch
        {
            "format ascii 1.0" => false,
            "format binary_little_endian 1.0" => true,
            _ => throw new EchoException("Expected ASCII or little-endian PLY.", 2)
        };
        var part = new AtlasPart { Image = Colour() };
        var element = "";
        var vertices = 0;
        var faces = 0;
        var fields = new Dictionary<string, string>();
        string[]? list = null;
        for (var line = Line(reader); line != "end_header"; line = Line(reader))
        {
            var row = Fields(line);
            switch (row)
            {
                case ["comment", "TextureFile", var texture]:
                    part.Image = File.ReadAllBytes(Companion(path, texture));
                    break;
                case ["element", "vertex", var count]:
                    element = "vertex";
                    vertices = int.Parse(count, CultureInfo.InvariantCulture);
                    break;
                case ["element", "face", var count]:
                    element = "face";
                    faces = int.Parse(count, CultureInfo.InvariantCulture);
                    break;
                case ["property", var type, var name] when element == "vertex":
                    fields.Add(name, type);
                    break;
                case ["property", "list", _, _, "vertex_indices" or "vertex_index"] when element == "face" && list == null:
                    list = row;
                    break;
                case ["property" or "element", ..]:
                    throw new EchoException("Unsupported PLY layout.", 2);
            }
        }

        if (list == null || vertices <= 0 || faces <= 0)
        {
            throw new EchoException("Expected PLY vertices and indexed faces.", 2);
        }

        var values = new Dictionary<string, double>();
        for (var i = 0; i < vertices; i++)
        {
            var row = binary ? [] : Fields(Line(reader));
            var j = 0;
            foreach (var field in fields)
            {
                var value = binary ? Scalar(reader, field.Value) : Number(row[j++]);
                if (!float.IsFinite((float)value))
                {
                    throw new EchoException("Invalid PLY coordinate.", 2);
                }

                values[field.Key] = value;
            }

            part.Mesh.Vertices.Add([values["x"], values["y"], values["z"]]);
            var u = values.GetValueOrDefault("u", values.GetValueOrDefault("s", .5));
            var v = values.GetValueOrDefault("v", values.GetValueOrDefault("t", .5));
            part.Uvs.Add([u, 1 - v]);
        }

        for (var i = 0; i < faces; i++)
        {
            var row = binary ? [] : Fields(Line(reader));
            var count = checked((int)(binary ? Scalar(reader, list[2]) : Number(row[0])));
            if (count is < 3 or > 65536)
            {
                throw new EchoException("Invalid PLY face size.", 2);
            }

            var face = new int[count];
            for (var j = 0; j < count; j++)
            {
                face[j] = checked((int)(binary ? Scalar(reader, list[3]) : Number(row[j + 1])));
            }

            AddPolygon(part, face);
        }

        return AtlasPacking.Combine([part], size);
    }
}
