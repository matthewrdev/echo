using Echo.Models;
using Echo.Geometry;

namespace Echo.Optimization;

internal sealed class BundleStep
{
    private readonly CameraState[] oldCameras;
    private readonly V3[] oldPoints;
    private readonly List<CameraPose> cameras;
    private readonly List<Track> tracks;

    public BundleStep(List<CameraPose> cameras, List<Track> tracks)
    {
        this.cameras = cameras;
        this.tracks = tracks;
        oldCameras = new CameraState[cameras.Count];
        oldPoints = GC.AllocateUninitializedArray<V3>(tracks.Count);
    }

    public void Apply(BundleParameterLayout layout, Photo[] photos, PointBlock[] blocks, ReadOnlySpan<double> delta)
    {
        var cameraIndices = layout.CameraIndices;
        var focalIndices = layout.FocalIndices;
        Span<double> cameraStep = stackalloc double[6];
        Span<double> pointRightHandSide = stackalloc double[3];
        Span<double> pointStep = stackalloc double[3];

        for (var i = 0; i < cameras.Count; i++)
        {
            oldCameras[i] = new CameraState(cameras[i]);
        }

        for (var i = 0; i < tracks.Count; i++)
        {
            oldPoints[i] = tracks[i].Point;
        }

        for (var i = 0; i < cameras.Count; i++)
        {
            var step = cameraStep;
            for (var axis = 0; axis < 6; axis++)
            {
                var index = cameraIndices[i][axis];
                step[axis] = index < 0 ? 0 : delta[index];
            }

            var translation = new V3(step[0], step[1], step[2]);
            if (translation.Length > 3)
            {
                translation = translation.Unit * 3;
            }

            cameras[i].Centre = (new V3(cameras[i].Centre) + translation).Array;
            var rotation = new V3(step[3], step[4], step[5]);
            if (rotation.Length > .07)
            {
                rotation = rotation.Unit * .07;
            }

            cameras[i].Rotation = CameraGeometry.Multiply(cameras[i].Rotation, Exponential(rotation));
            cameras[i].FocalPixels = Math.Clamp(cameras[i].FocalPixels * Math.Exp(Math.Clamp(delta[focalIndices[i]], -.025, .025)), photos[i].FocalPixels * .65, photos[i].FocalPixels * 1.5);
        }

        for (var i = 0; i < tracks.Count; i++)
        {
            var block = blocks[i];
            var rhs = pointRightHandSide;
            block.B.CopyTo(rhs);
            foreach (var cross in block.Cross)
            {
                var update = delta[cross.Key];
                rhs[0] -= cross.X * update;
                rhs[1] -= cross.Y * update;
                rhs[2] -= cross.Z * update;
            }

            BundleMatrix.Multiply(block.Inverse, rhs, pointStep);
            var step = new V3(pointStep[0], pointStep[1], pointStep[2]);
            if (step.Length > 5)
            {
                step = step.Unit * 5;
            }

            tracks[i].Point += step;
        }
    }

    public void Restore()
    {
        for (var i = 0; i < cameras.Count; i++)
        {
            oldCameras[i].Restore(cameras[i]);
        }

        for (var i = 0; i < tracks.Count; i++)
        {
            tracks[i].Point = oldPoints[i];
        }
    }

    private static double[] Exponential(V3 rotationVector)
    {
        var angle = rotationVector.Length;
        if (angle < 1e-12)
        {
            return [1, 0, 0, 0, 1, 0, 0, 0, 1];
        }

        var n = rotationVector / angle;
        var c = Math.Cos(angle);
        var s = Math.Sin(angle);
        var t = 1 - c;
        return [c + n.X * n.X * t, n.X * n.Y * t - n.Z * s, n.X * n.Z * t + n.Y * s, n.Y * n.X * t + n.Z * s, c + n.Y * n.Y * t, n.Y * n.Z * t - n.X * s, n.Z * n.X * t - n.Y * s, n.Z * n.Y * t + n.X * s, c + n.Z * n.Z * t];
    }
}
