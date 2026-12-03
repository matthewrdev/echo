using Echo.Models;
using Echo.Geometry;
using MathNet.Numerics.LinearAlgebra.Double;

namespace Echo.Reconstruction;

public static class CameraRegistrar
{
    /// <summary>Registers a camera from 2D-to-3D observations using RANSAC over calibrated DLT and planar candidates.</summary>
    /// <seealso href="https://www.robots.ox.ac.uk/~vgg/hzbook/">Hartley and Zisserman (2004), Multiple View Geometry</seealso>
    /// <seealso href="https://www.sri.com/wp-content/uploads/2021/12/ransac-publication.pdf">Fischler and Bolles (1981), RANSAC</seealso>
    public static CameraPose? Register(Photo photo, List<ImagePair> pairs, IEnumerable<CloudPoint> points,
        Random random, CancellationToken cancellation = default)
    {
        return Register(photo, new CameraRegistrationIndex(pairs, points, cancellation), random, cancellation);
    }

    public static CameraPose? FitPlanar(Photo photo, IReadOnlyList<CameraControlPoint> controls)
    {
        var observations = controls.Select(control => new Observation
        {
            Pixel = control.Pixel,
            Point = control.Position.Array
        }).ToArray();
        return observations.Length >= 4 ? PlanarPoseEstimator.Fit(photo, observations) : null;
    }

    internal static CameraPose? Register(Photo photo, CameraRegistrationIndex index, Random random, CancellationToken cancellation)
    {
        return Register(photo, index.Collect(photo.Id, cancellation), random, cancellation);
    }

    private static CameraPose? Register(Photo photo, List<Observation> observations, Random random, CancellationToken cancellation)
    {
        if (observations.Count < 30)
        {
            return null;
        }

        CameraPose? best = null;
        var bestInliers = new List<Observation>();
        var inliers = new List<Observation>(observations.Count);
        var sample = new Observation[6];
        var indices = Enumerable.Range(0, observations.Count).ToArray();
        var generalWorkspace = new CameraNullspaceWorkspace(12);
        var planarWorkspace = new CameraNullspaceWorkspace(9);
        var maximumIterations = 8192;
        for (var iteration = 0; iteration < maximumIterations; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var slot = 0; slot < sample.Length; slot++)
            {
                var selected = random.Next(slot, indices.Length);
                var previous = indices[slot];
                indices[slot] = indices[selected];
                indices[selected] = previous;
                sample[slot] = observations[indices[slot]];
            }

            for (var candidate = 0; candidate < 2; candidate++)
            {
                var pose = candidate == 0 ? FitPose(photo, sample, generalWorkspace)
                    : PlanarPoseEstimator.Fit(photo, sample, planarWorkspace);
                if (pose == null)
                {
                    continue;
                }

                var projection = new CameraProjector(photo, pose);
                inliers.Clear();
                foreach (var observation in observations)
                {
                    var p = projection.Project(new V3(observation.Point));
                    if (p.HasValue && Math.Sqrt(CameraGeometry.Square(p.Value.X - observation.Pixel[0]) + CameraGeometry.Square(p.Value.Y - observation.Pixel[1])) < 10)
                    {
                        inliers.Add(observation);
                    }
                }

                if (inliers.Count > bestInliers.Count)
                {
                    best = pose;
                    var previous = bestInliers;
                    bestInliers = inliers;
                    inliers = previous;
                    var ratio = (double)bestInliers.Count / observations.Count;
                    var miss = Math.Clamp(1 - Math.Pow(ratio, sample.Length), 1e-12, 1 - 1e-12);
                    var required = (int)Math.Min(8192, Math.Ceiling(Math.Log(.001) / Math.Log(miss)));
                    maximumIterations = Math.Min(maximumIterations, Math.Max(128, required));
                }
            }
        }

        if (bestInliers.Count < 30 || bestInliers.Count < observations.Count * .25)
        {
            return null;
        }

        return best?.Source == "visual planar registration"
            ? PlanarPoseEstimator.Fit(photo, bestInliers, planarWorkspace) ?? best
            : FitPose(photo, bestInliers, generalWorkspace) ?? best;
    }

    internal static CameraPose? FitPose(Photo photo, IReadOnlyList<Observation> observations, CameraNullspaceWorkspace workspace)
    {
        var mean = new V3();
        foreach (var observation in observations)
        {
            mean += new V3(observation.Point);
        }

        mean /= observations.Count;
        double scale = 0;
        foreach (var observation in observations)
        {
            scale += (new V3(observation.Point) - mean).Length;
        }

        scale /= observations.Count;
        if (scale < 1e-8)
        {
            return null;
        }

        workspace.Reset(observations.Count);
        Span<double> equation = stackalloc double[12];
        Span<double> x = stackalloc double[4];
        x[3] = 1;
        for (var i = 0; i < observations.Count; i++)
        {
            var p = (new V3(observations[i].Point) - mean) / scale;
            var ray = CameraGeometry.Ray(photo, observations[i].Pixel);
            x[0] = p.X;
            x[1] = p.Y;
            x[2] = p.Z;
            equation.Clear();
            for (var j = 0; j < 4; j++)
            {
                equation[j] = x[j];
                equation[8 + j] = -ray.X * x[j];
            }

            workspace.AddEquation(equation);
            equation.Clear();
            for (var j = 0; j < 4; j++)
            {
                equation[4 + j] = x[j];
                equation[8 + j] = -ray.Y * x[j];
            }

            workspace.AddEquation(equation);
        }

        var vector = workspace.Solve();
        var pmat = DenseMatrix.Create(3, 4, (r, c) => vector[r * 4 + c]);
        var rot = pmat.SubMatrix(0, 3, 0, 3);
        if (rot.Determinant() < 0)
        {
            pmat *= -1;
            rot *= -1;
        }

        var svd = rot.Svd(true);
        var magnitude = (svd.S[0] + svd.S[1] + svd.S[2]) / 3;
        if (magnitude < 1e-10)
        {
            return null;
        }

        var r = svd.U * svd.VT;
        if (r.Determinant() < 0)
        {
            return null;
        }

        var centreNormal = -r.TransposeThisAndMultiply(pmat.Column(3) / magnitude);
        return new CameraPose
        {
            ImageId = photo.Id,
            Source = "visual DLT registration",
            Rotation = r.Transpose().ToRowMajorArray(),
            Centre = (new V3(centreNormal[0], centreNormal[1], centreNormal[2]) * scale + mean).Array
        };
    }
}
