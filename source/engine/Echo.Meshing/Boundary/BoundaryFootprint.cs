using Echo.Geometry;
using Echo.Meshing.Geometry;

namespace Echo.Meshing.Boundary;

// Distances to the outside and to the thick interior give a morphological
// opening at a scale relative to the scan. Enclosed voids are not exterior.
internal sealed class BoundaryFootprint
{
    private const int Size = 320;
    private const int Pixels = Size * Size;
    private readonly BoundaryProjection projection;
    private readonly float[] clearance = new float[Pixels];
    private readonly float[] core = new float[Pixels];

    public BoundaryFootprint(BoundaryProjection projection, SurfaceGeometryReader reader, int faces,
        int radius, CancellationToken cancellation)
    {
        this.projection = projection;
        for (var i = 0; i < faces; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = reader.Triangle(reader.Face(i));
            Rasterize(Project(triangle.A), Project(triangle.B), Project(triangle.C));
        }

        FillInterior();
        Transform(clearance);
        var found = false;
        for (var i = 0; i < Pixels; i++)
        {
            found |= clearance[i] >= radius;
            core[i] = clearance[i] >= radius ? 0 : Size * 2;
        }

        if (found)
        {
            Transform(core);
        }
        else
        {
            Array.Clear(core);
        }
    }

    public float Clearance(V3 point)
    {
        var xy = Project(point);
        return clearance[(int)xy.Y * Size + (int)xy.X];
    }

    public double Reach(V3 point, int radius)
    {
        var xy = Project(point);
        var index = (int)xy.Y * Size + (int)xy.X;
        return (core[index] - radius) / radius;
    }

    private V3 Project(V3 point)
    {
        var d = (point - projection.Origin) * ((Size - 4) / projection.Span);
        return new V3(Size / 2 + d.Dot(projection.Right), Size / 2 + d.Dot(projection.Up), 0);
    }

    private void Rasterize(V3 a, V3 b, V3 c)
    {
        if (a.Y > b.Y)
        {
            (a, b) = (b, a);
        }

        if (b.Y > c.Y)
        {
            (b, c) = (c, b);
        }

        if (a.Y > b.Y)
        {
            (a, b) = (b, a);
        }

        for (var y = (int)a.Y; y <= (int)c.Y; y++)
        {
            var low = Math.Max(a.Y, y);
            var high = Math.Min(c.Y, y + 1);
            var x1 = Interpolate(a, c, low);
            var x2 = Interpolate(a, c, high);
            var x3 = low < b.Y ? Interpolate(a, b, low) : Interpolate(b, c, low);
            var x4 = high < b.Y ? Interpolate(a, b, high) : Interpolate(b, c, high);
            var left = Math.Min(Math.Min(x1, x2), Math.Min(x3, x4));
            var right = Math.Max(Math.Max(x1, x2), Math.Max(x3, x4));
            if (b.Y >= low && b.Y <= high)
            {
                left = Math.Min(left, b.X);
                right = Math.Max(right, b.X);
            }

            Array.Fill(clearance, 1f, y * Size + (int)left, (int)right - (int)left + 1);
        }

        double Interpolate(V3 first, V3 last, double y) =>
            first.Y == last.Y ? first.X : first.X + (last.X - first.X) * ((y - first.Y) / (last.Y - first.Y));
    }

    private void FillInterior()
    {
        var queue = new int[Pixels];
        var count = 0;
        Visit(0);
        for (var i = 0; i < count; i++)
        {
            var p = queue[i];
            if (p % Size > 0)
            {
                Visit(p - 1);
            }

            if (p % Size < Size - 1)
            {
                Visit(p + 1);
            }

            if (p >= Size)
            {
                Visit(p - Size);
            }

            if (p < Pixels - Size)
            {
                Visit(p + Size);
            }
        }

        for (var i = 0; i < Pixels; i++)
        {
            clearance[i] = clearance[i] < 0 ? 0 : Size * 2;
        }

        void Visit(int index)
        {
            if (clearance[index] == 0)
            {
                clearance[index] = -1;
                queue[count++] = index;
            }
        }
    }

    private void Transform(float[] values)
    {
        for (var i = Size + 1; i < Pixels - Size - 1; i++)
        {
            Relax(i, 1);
        }

        for (var i = Pixels - Size - 2; i > Size; i--)
        {
            Relax(i, -1);
        }

        void Relax(int i, int direction)
        {
            var row = i - Size * direction;
            var straight = Math.Min(values[i - direction], values[row]) + 1;
            var diagonal = Math.Min(values[row - 1], values[row + 1]) + 1.414214f;
            values[i] = Math.Min(values[i], Math.Min(straight, diagonal));
        }
    }
}
