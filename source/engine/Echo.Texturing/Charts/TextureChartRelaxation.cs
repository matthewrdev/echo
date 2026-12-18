using Echo.Geometry;

namespace Echo.Texturing.Charts;

internal static class TextureChartRelaxation
{
    // Minimize area-weighted distance from each face Jacobian to a proper
    // rotation. The existing chart validator decides whether to use the result.
    internal static bool TryRelax(TextureChartMesh chart, double[] coordinates,
        CancellationToken cancellation, bool compactAtlas)
    {
        cancellation.ThrowIfCancellationRequested();
        var invalidDomain = chart.Boundary.Length < 3 || coordinates.Length != chart.Points.Length * 2;
        if (invalidDomain || !(chart.Area > 0))
        {
            return false;
        }

        var frames = new V3[chart.Triangles.Count];
        var inverseDiagonal = new double[chart.Points.Length];
        var mappedArea = Prepare(chart, coordinates, frames, inverseDiagonal, cancellation);
        if (!(mappedArea > 0) || !double.IsFinite(mappedArea))
        {
            return false;
        }

        // A fold can fail validation before the usual area normalization.
        var scale = Math.Sqrt(chart.Area / mappedArea);
        var current = new double[coordinates.Length];
        var previous = new double[coordinates.Length];
        var gradient = new double[coordinates.Length];
        for (var index = 0; index < current.Length; index++)
        {
            current[index] = (coordinates[index] - coordinates[index % 2]) * scale;
        }

        for (var step = 1; step <= 24; step++)
        {
            cancellation.ThrowIfCancellationRequested();
            Array.Clear(gradient);
            for (var face = 0; face < frames.Length; face++)
            {
                Accumulate(chart.Triangles[face], frames[face], current, gradient);
            }

            var momentum = (step - 1d) / (step + 2d);
            for (var index = 0; index < current.Length; index++)
            {
                var next = current[index] + gradient[index] * inverseDiagonal[index / 2];
                current[index] = next + momentum * (next - previous[index]);
                previous[index] = next;
            }

            if (step is 4 or 12 or 24)
            {
                // Validation rescales its input. Reuse the gradient buffer so a
                // rejected candidate cannot change the iterate or the caller's map.
                previous.CopyTo(gradient, 0);
                if (TextureChartValidation.Accept(chart, gradient, cancellation, compactAtlas))
                {
                    gradient.CopyTo(coordinates, 0);
                    return true;
                }
            }
        }

        return false;
    }

    private static double Prepare(TextureChartMesh chart, double[] uv, V3[] frames,
        double[] diagonal, CancellationToken cancellation)
    {
        var mappedArea = 0d;
        for (var index = 0; index < frames.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = chart.Triangles[index];
            var a = triangle.A;
            var b = triangle.B;
            var c = triangle.C;
            var edge = chart.Points[b] - chart.Points[a];
            var other = chart.Points[c] - chart.Points[a];
            var length = edge.Length;
            var twiceArea = edge.Cross(other).Length;
            if (!(length > 0) || !(twiceArea > 0))
            {
                return 0;
            }

            // Intrinsic triangle corners are (0, 0), (length, 0), (x, y).
            var x = edge.Dot(other) / length;
            var y = twiceArea / length;
            frames[index] = new V3(length, x, y);
            diagonal[a] += ((x - length) * (x - length) + y * y) / twiceArea;
            diagonal[b] += (x * x + y * y) / twiceArea;
            diagonal[c] += length * length / twiceArea;

            var abU = uv[b * 2] - uv[a * 2];
            var abV = uv[b * 2 + 1] - uv[a * 2 + 1];
            var acU = uv[c * 2] - uv[a * 2];
            var acV = uv[c * 2 + 1] - uv[a * 2 + 1];
            mappedArea += Math.Abs(abU * acV - abV * acU) * .5;
        }

        for (var vertex = 0; vertex < diagonal.Length; vertex++)
        {
            if (!(diagonal[vertex] > 0))
            {
                return 0;
            }

            // A three-corner element is bounded by three times its diagonal.
            diagonal[vertex] = 1d / (3 * diagonal[vertex]);
        }

        return mappedArea;
    }

    private static void Accumulate(TextureChartTriangle triangle, V3 frame, double[] uv, double[] gradient)
    {
        var a = triangle.A * 2;
        var b = triangle.B * 2;
        var c = triangle.C * 2;
        var length = frame.X;
        var x = frame.Y;
        var y = frame.Z;
        var j00 = (uv[b] - uv[a]) / length;
        var j10 = (uv[b + 1] - uv[a + 1]) / length;
        var j01 = (uv[c] - uv[a] - j00 * x) / y;
        var j11 = (uv[c + 1] - uv[a + 1] - j10 * x) / y;

        var real = j00 + j11;
        var imaginary = j10 - j01;
        var norm = Math.Sqrt(real * real + imaginary * imaginary);
        var cosine = norm > 0 ? real / norm : 1;
        var sine = norm > 0 ? imaginary / norm : 0;

        // Scatter twiceArea * (rotation - Jacobian) * grad(barycentric).
        var secondU = -sine - j01;
        var secondV = cosine - j11;
        var bu = y * (cosine - j00) - x * secondU;
        var bv = y * (sine - j10) - x * secondV;
        var cu = length * secondU;
        var cv = length * secondV;
        gradient[b] += bu;
        gradient[b + 1] += bv;
        gradient[c] += cu;
        gradient[c + 1] += cv;
        gradient[a] -= bu + cu;
        gradient[a + 1] -= bv + cv;
    }
}
