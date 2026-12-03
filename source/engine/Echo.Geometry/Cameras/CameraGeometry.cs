using Echo.Models;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;

namespace Echo.Geometry;

public static class CameraGeometry
{
    public static V3 Rotate(double[] rotation, V3 vector) => new(rotation[0] * vector.X + rotation[1] * vector.Y + rotation[2] * vector.Z, rotation[3] * vector.X + rotation[4] * vector.Y + rotation[5] * vector.Z, rotation[6] * vector.X + rotation[7] * vector.Y + rotation[8] * vector.Z);

    public static double[] Transpose(double[] rotation) => [rotation[0], rotation[3], rotation[6], rotation[1], rotation[4], rotation[7], rotation[2], rotation[5], rotation[8]];

    public static double[] Multiply(double[] leftMatrix, double[] rightMatrix)
    {
        var r = new double[9];
        Multiply(leftMatrix, rightMatrix, r);
        return r;
    }

    public static void Multiply(ReadOnlySpan<double> leftMatrix, ReadOnlySpan<double> rightMatrix, Span<double> result)
    {
        result.Clear();
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var k = 0; k < 3; k++)
                {
                    result[i * 3 + j] += leftMatrix[i * 3 + k] * rightMatrix[k * 3 + j];
                }
            }
        }
    }

    public static double[] AttitudeRotation(Attitude attitude)
    {
        var yaw = attitude.Yaw * Math.PI / 180;
        var pitch = attitude.Pitch * Math.PI / 180;
        var roll = attitude.Roll * Math.PI / 180;
        var forward = new V3(Math.Sin(yaw) * Math.Cos(pitch), Math.Sin(pitch), -Math.Cos(yaw) * Math.Cos(pitch));
        var right = new V3(Math.Cos(yaw), 0, Math.Sin(yaw));
        var down = (forward).Cross(right);
        var rolledRight = right * Math.Cos(roll) + down * Math.Sin(roll);
        var rolledDown = down * Math.Cos(roll) - right * Math.Sin(roll);
        return [rolledRight.X, rolledDown.X, forward.X, rolledRight.Y, rolledDown.Y, forward.Y, rolledRight.Z, rolledDown.Z, forward.Z];
    }

    // WGS84 ECEF -> local East/Up/South. Unknown vertical datum is retained in the sidecar.
    public static V3 ToLocal(GeoPosition position, GeoPosition origin)
    {
        var delta = Ecef(position) - Ecef(origin);
        var lat = origin.Latitude * Math.PI / 180;
        var lon = origin.Longitude * Math.PI / 180;
        var east = -Math.Sin(lon) * delta.X + Math.Cos(lon) * delta.Y;
        var north = -Math.Sin(lat) * Math.Cos(lon) * delta.X - Math.Sin(lat) * Math.Sin(lon) * delta.Y + Math.Cos(lat) * delta.Z;
        var up = Math.Cos(lat) * Math.Cos(lon) * delta.X + Math.Cos(lat) * Math.Sin(lon) * delta.Y + Math.Sin(lat) * delta.Z;
        return new V3(east, up, -north);
    }

    public static double[] LocalToEcefMatrix(GeoPosition origin)
    {
        var lat = origin.Latitude * Math.PI / 180;
        var lon = origin.Longitude * Math.PI / 180;
        var p = Ecef(origin);
        return [-Math.Sin(lon), Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat) * Math.Cos(lon), p.X, Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat) * Math.Sin(lon), p.Y, 0, Math.Sin(lat), -Math.Cos(lat), p.Z, 0, 0, 0, 1];
    }

    public static V3 Ecef(GeoPosition position)
    {
        const double a = 6378137;
        const double e2 = 6.69437999014e-3;
        var lat = position.Latitude * Math.PI / 180;
        var lon = position.Longitude * Math.PI / 180;
        var h = position.Altitude ?? 0;
        var n = a / Math.Sqrt(1 - e2 * Math.Sin(lat) * Math.Sin(lat));
        return new V3((n + h) * Math.Cos(lat) * Math.Cos(lon), (n + h) * Math.Cos(lat) * Math.Sin(lon), (n * (1 - e2) + h) * Math.Sin(lat));
    }

    public static double Focal(Photo photo, CameraPose? camera = null) => camera?.FocalPixels > 0 ? camera.FocalPixels : photo.FocalPixels;

    public static V3 Ray(Photo photo, double[] pixel, CameraPose? camera = null) => new((pixel[0] - photo.Width * .5) / Focal(photo, camera), (pixel[1] - photo.Height * .5) / Focal(photo, camera), 1);

    public static double[]? Project(Photo photo, CameraPose pose, V3 point) => ProjectPoint(photo, pose, point)?.Array;

    public static V3? ProjectPoint(Photo photo, CameraPose pose, V3 point)
    {
        var delta = point - new V3(pose.Centre);
        var rotation = pose.Rotation;
        var p = new V3(
            rotation[0] * delta.X + rotation[3] * delta.Y + rotation[6] * delta.Z,
            rotation[1] * delta.X + rotation[4] * delta.Y + rotation[7] * delta.Z,
            rotation[2] * delta.X + rotation[5] * delta.Y + rotation[8] * delta.Z);
        return p.Z > 1e-8 ? new V3(Focal(photo, pose) * p.X / p.Z + photo.Width * .5, Focal(photo, pose) * p.Y / p.Z + photo.Height * .5, p.Z) : null;
    }

    /// <summary>Triangulates the midpoint of closest camera-ray points, rejecting weak parallax and reprojection failures.</summary>
    /// <seealso href="https://www.robots.ox.ac.uk/~vgg/hzbook/">Hartley and Zisserman (2004), Multiple View Geometry</seealso>
    public static Triangulated? Triangulate(Photo leftPhoto, Photo rightPhoto, CameraPose leftCamera, CameraPose rightCamera, Match match, double maximumReprojectionErrorPixels = 12)
    {
        var da = Rotate(leftCamera.Rotation, Ray(leftPhoto, match.A, leftCamera)).Unit;
        var db = Rotate(rightCamera.Rotation, Ray(rightPhoto, match.B, rightCamera)).Unit;
        var baseline = new V3(rightCamera.Centre) - new V3(leftCamera.Centre);
        var dot = (da).Dot(db);
        var det = 1 - dot * dot;
        if (det < .000025)
        {
            return null;
        }

        var ta = ((baseline).Dot(da) - dot * (baseline).Dot(db)) / det;
        var tb = (dot * (baseline).Dot(da) - (baseline).Dot(db)) / det;
        if (ta <= 0 || tb <= 0 || ta > 5000 || tb > 5000)
        {
            return null;
        }

        var point = (new V3(leftCamera.Centre) + da * ta + new V3(rightCamera.Centre) + db * tb) * .5;
        var pa = ProjectPoint(leftPhoto, leftCamera, point);
        var pb = ProjectPoint(rightPhoto, rightCamera, point);
        if (pa == null || pb == null)
        {
            return null;
        }

        var error = Math.Sqrt((Square(pa.Value.X - match.A[0]) + Square(pa.Value.Y - match.A[1]) + Square(pb.Value.X - match.B[0]) + Square(pb.Value.Y - match.B[1])) * .5);
        return error <= maximumReprojectionErrorPixels ? new Triangulated
        {
            Point = point,
            Error = error
        }

        : null;
    }

    public static double Square(double x) => x * x;

    /// <summary>Recovers relative pose from an essential matrix and selects the decomposition with valid triangulated points.</summary>
    /// <seealso href="https://www.robots.ox.ac.uk/~vgg/hzbook/">Hartley and Zisserman (2004), Multiple View Geometry</seealso>
    public static RelativePose? EstimateRelative(Photo leftPhoto, Photo rightPhoto, List<Match> matches, CancellationToken cancellation = default)
    {
        var verified = FundamentalMatrixEstimator.Estimate(matches, Math.Max(leftPhoto.Width, rightPhoto.Width) / 1000.0, cancellation);
        if (verified == null)
        {
            return null;
        }

        var best = verified.Inliers;
        var matrix = DenseMatrix.Create(3, 3, (row, column) => verified.Matrix[row * 3 + column]);
        var leftCalibration = Calibration(leftPhoto);
        var rightCalibration = Calibration(rightPhoto);
        var final = (rightCalibration.Transpose() * matrix * leftCalibration).Svd(true);
        var u = final.U;
        var vt = final.VT;
        if (u.Determinant() < 0)
        {
            u.SetColumn(2, -u.Column(2));
        }

        if (vt.Determinant() < 0)
        {
            vt.SetRow(2, -vt.Row(2));
        }

        var w = DenseMatrix.OfArray(new double[,] { { 0, -1, 0 }, { 1, 0, 0 }, { 0, 0, 1 } });
        RelativePose? result = null;
        var most = 0;
        foreach (var rotation in new[]
        {
            u * w * vt,
            u * w.Transpose() * vt
        }
        )
        {
            foreach (var sign in new[]
            {
                1.0,
                -1.0
            }
            )
            {
                var r = rotation.ToRowMajorArray();
                var t = (u.Column(2) * sign).ToArray();
                var inverse = Transpose(r);
                var poseA = new CameraPose();
                var poseB = new CameraPose
                {
                    Rotation = inverse,
                    Centre = (Rotate(inverse, new V3(t)) * -1).Array
                };
                var count = 0;
                foreach (var match in best)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (Triangulate(leftPhoto, rightPhoto, poseA, poseB, match, 20) != null)
                    {
                        count++;
                    }
                }

                if (count > most)
                {
                    most = count;
                    result = new RelativePose
                    {
                        Rotation = r,
                        Translation = t,
                        Inliers = best
                    };
                }
            }
        }

        return most >= 10 ? result : null;
    }
    private static Matrix<double> Calibration(Photo photo)
    {
        return DenseMatrix.OfArray(new[,]
        {
            { photo.FocalPixels, 0, photo.Width * .5 },
            { 0, photo.FocalPixels, photo.Height * .5 },
            { 0, 0, 1.0 }
        });
    }

}
