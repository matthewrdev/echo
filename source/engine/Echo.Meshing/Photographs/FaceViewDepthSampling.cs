using Echo.Geometry;

namespace Echo.Meshing.Photographs;

internal static class FaceViewDepthSampling
{
    public static FaceViewDepthSample Sample(DepthView view, V3 point, V3 localNormal, double planeDistance)
    {
        var local = CameraGeometry.Rotate(view.Inverse, point - view.Centre);
        if (!(local.Z > 0) || !double.IsFinite(local.Z))
        {
            return default;
        }

        var x = local.X / local.Z * view.Focal + view.Map.Width * .5;
        var y = local.Y / local.Z * view.Focal + view.Map.Height * .5;
        var insideX = x >= 0 && x < view.Map.Width - 1;
        var insideY = y >= 0 && y < view.Map.Height - 1;
        if (!insideX || !insideY)
        {
            return default;
        }

        var ix = (int)x;
        var iy = (int)y;
        var weight = 0.0;
        var error = 0.0;
        for (var dy = 0; dy <= 1; dy++)
        {
            for (var dx = 0; dx <= 1; dx++)
            {
                var contribution = (dx == 0 ? 1 - (x - ix) : x - ix) * (dy == 0 ? 1 - (y - iy) : y - iy);
                if (!(contribution > 0))
                {
                    continue;
                }

                var depth = view.Map.DepthAt((iy + dy) * view.Map.Width + ix + dx);
                if (!(depth > 0) || !float.IsFinite(depth))
                {
                    continue;
                }

                // Compare each measured pixel with the triangle plane at that
                // pixel's ray. A steep observed cliff can have a large depth
                // gradient without being a foreground/background discontinuity.
                var ray = new V3((ix + dx - view.Map.Width * .5) / view.Focal,
                    (iy + dy - view.Map.Height * .5) / view.Focal, 1);
                var expected = planeDistance / localNormal.Dot(ray);
                if (!(expected > 0) || !double.IsFinite(expected))
                {
                    return new FaceViewDepthSample(true, double.PositiveInfinity);
                }

                var tolerance = Math.Max(expected * .025, expected / view.Focal * 3);
                // Absolute per-pixel residuals cannot cancel when foreground
                // and background happen to average to the triangle's depth.
                error += contribution * Math.Abs(depth - expected) / tolerance;
                weight += contribution;
            }
        }

        return weight >= .5 ? new FaceViewDepthSample(true, error / weight) : default;
    }
}
