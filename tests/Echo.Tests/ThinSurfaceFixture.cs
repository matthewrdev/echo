using Echo.Models;

namespace Echo.Tests;

internal static class ThinSurfaceFixture
{
    public static Surface Create(int size = 32)
    {
        var surface = new Surface();
        for (var side = 0; side < 2; side++)
        {
            for (var y = 0; y <= size; y++)
            {
                for (var x = 0; x <= size; x++)
                {
                    var px = x * 2.0 / size;
                    var py = y * 2.0 / size;
                    surface.Vertices.Add([px, py, .12 * Math.Sin(px * 5) * Math.Sin(py * 5) + side * .015]);
                }
            }
        }

        int Vertex(int x, int y, int side) => side * (size + 1) * (size + 1) + y * (size + 1) + x;
        for (var side = 0; side < 2; side++)
        {
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var a = Vertex(x, y, side);
                    var b = Vertex(x + 1, y, side);
                    var c = Vertex(x + 1, y + 1, side);
                    var d = Vertex(x, y + 1, side);
                    surface.Faces.Add(side == 0 ? [a, c, b] : [a, b, c]);
                    surface.Faces.Add(side == 0 ? [a, d, c] : [a, c, d]);
                }
            }
        }

        for (var index = 0; index < size; index++)
        {
            Join(Vertex(index, 0, 0), Vertex(index + 1, 0, 0));
            Join(Vertex(size, index, 0), Vertex(size, index + 1, 0));
            Join(Vertex(index + 1, size, 0), Vertex(index, size, 0));
            Join(Vertex(0, index + 1, 0), Vertex(0, index, 0));
        }

        return surface;

        void Join(int first, int second)
        {
            var offset = (size + 1) * (size + 1);
            surface.Faces.Add([first, second, second + offset]);
            surface.Faces.Add([first, second + offset, first + offset]);
        }
    }
}
