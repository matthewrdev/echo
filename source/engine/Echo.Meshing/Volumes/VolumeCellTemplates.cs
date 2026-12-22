namespace Echo.Meshing.Volumes;

// Per extraction, cache only the combinations of straight faces actually used.
// Both cells sharing a face decide from the same four values in the same order.
internal sealed class VolumeCellTemplates
{
    private readonly VolumeFaceCrossing[] crossings;
    private readonly VolumeCellPattern?[] patterns;
    private readonly VolumeFaceCrossing? body;
    private readonly VolumeCornerCut? cornerCut;
    private readonly int bodyDiagonal;
    private readonly int bodyEndpoint;

    public VolumeCellTemplates(int signs, ReadOnlySpan<Grid> offsets)
    {
        var original = new VolumeCellPattern(signs, offsets);
        var faces = new List<VolumeFaceCrossing>();
        AddFace(0, 1, 2, 3);
        AddFace(4, 5, 6, 7);
        AddFace(0, 1, 5, 4);
        AddFace(3, 2, 6, 7);
        AddFace(0, 3, 7, 4);
        AddFace(1, 2, 6, 5);
        crossings = faces.ToArray();

        // The cut through the body diagonal is internal to this cell.
        // Collapsing it must leave every shared face unchanged.
        body = signs switch
        {
            0x99 or 0x66 => Crossing(0, 1, 6, 7, false),
            0x33 or 0xcc => Crossing(0, 3, 6, 5, false),
            0x0f or 0xf0 => Crossing(0, 4, 6, 2, false),
            _ => null
        };
        cornerCut = signs switch
        {
            0x01 or 0xfe => new VolumeCornerCut(0, 6, 1, 3, 4),
            0x40 or 0xbf => new VolumeCornerCut(6, 0, 7, 5, 2),
            0x03 or 0xfc => new VolumeCornerCut(0, 6, 1, 3, 4, 2, 5),
            0x09 or 0xf6 => new VolumeCornerCut(0, 6, 3, 1, 4, 2, 7),
            0x11 or 0xee => new VolumeCornerCut(0, 6, 4, 1, 3, 5, 7),
            0xc0 or 0x3f => new VolumeCornerCut(6, 0, 7, 5, 2, 4, 3),
            0x60 or 0x9f => new VolumeCornerCut(6, 0, 5, 7, 2, 4, 1),
            0x44 or 0xbb => new VolumeCornerCut(6, 0, 2, 7, 5, 3, 1),
            _ => null
        };
        bodyDiagonal = original.EdgeIndex(0, 6);
        bodyEndpoint = cornerCut is { } cut ? original.EdgeIndex(cut.Origin, cut.V) : body?.Endpoint ?? -1;
        patterns = new VolumeCellPattern[(1 << crossings.Length) + (bodyEndpoint >= 0 ? 1 : 0)];
        patterns[0] = original;

        VolumeFaceCrossing Crossing(int a, int b, int c, int d, bool corner)
            => new(a, b, c, d, original.EdgeIndex(a, c), original.EdgeIndex(a, b), corner);

        bool Negative(int corner) => (signs & (1 << corner)) != 0;

        void AddFace(int a, int b, int c, int d)
        {
            if (Negative(a) == Negative(c))
            {
                return;
            }

            var corner = Negative(b) == Negative(d);
            if (corner && Negative(a) == Negative(b))
            {
                (a, c) = (c, a);
            }
            else if (Negative(a) == Negative(b))
            {
                (b, d) = (d, b);
            }

            faces.Add(Crossing(a, b, c, d, corner));
        }
    }

    public VolumeCellPattern Resolve(ReadOnlySpan<float> values)
    {
        var mask = 0;
        for (var i = 0; i < crossings.Length; i++)
        {
            if (crossings[i].IsStraight(values))
            {
                mask |= 1 << i;
            }
        }

        var straightSides = mask == (1 << crossings.Length) - 1;
        var flatten = straightSides && CanRemoveCentre(values);
        var index = flatten ? mask + 1 : mask;
        return patterns[index] ??= Join(mask, flatten);
    }

    private bool CanRemoveCentre(ReadOnlySpan<float> values)
    {
        if (body is { } centre)
        {
            return centre.IsStraight(values);
        }

        return cornerCut is { } cut && cut.CanRemoveCentre(values);
    }

    private VolumeCellPattern Join(int mask, bool flatten)
    {
        var original = patterns[0]!;
        var edges = new List<VolumeCornerEdge>();
        var triangles = new List<VolumeCellTriangle>();
        Span<int> remap = stackalloc int[original.Edges.Length];
        for (var i = 0; i < remap.Length; i++)
        {
            remap[i] = i;
        }

        for (var i = 0; i < crossings.Length; i++)
        {
            if ((mask & (1 << i)) != 0)
            {
                remap[crossings[i].Diagonal] = crossings[i].Endpoint;
            }
        }

        if (flatten)
        {
            remap[bodyDiagonal] = bodyEndpoint;
        }

        foreach (var triangle in original.Triangles)
        {
            var a = remap[triangle.A];
            var b = remap[triangle.B];
            var c = remap[triangle.C];
            var collapsed = a == b || a == c || b == c;
            if (!collapsed)
            {
                triangles.Add(new VolumeCellTriangle(Use(a), Use(b), Use(c)));
            }
        }

        return new VolumeCellPattern(edges.ToArray(), triangles.ToArray());

        int Use(int index)
        {
            var edge = original.Edges[index];
            var found = edges.IndexOf(edge);
            if (found >= 0)
            {
                return found;
            }

            edges.Add(edge);
            return edges.Count - 1;
        }
    }
}
