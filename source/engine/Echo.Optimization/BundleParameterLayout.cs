using Echo.Models;

namespace Echo.Optimization;

internal sealed class BundleParameterLayout
{
    public BundleParameterLayout(ReconstructionScene scene, Photo[] photos, bool hasPreciseReference, int controlCount, bool calibrate)
    {
        var cameras = scene.Cameras;
        // A local reconstruction has seven gauge freedoms: the first pose and
        // one scale coordinate. Fixing the whole second centre also freezes
        // its baseline direction, preventing correction of a noisy seed pose.
        var scaleAxis = cameras.Count > 1
            ? Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(cameras[1].Centre[axis] - cameras[0].Centre[axis]))
            : 0;
        var parameter = 0;
        var cameraIndices = new int[cameras.Count][];
        for (var i = 0; i < cameras.Count; i++)
        {
            cameraIndices[i] = new int[6];
            for (var j = 0; j < 6; j++)
            {
                var anchorsFirstPose = i == 0 && (!hasPreciseReference || j >= 3);
                var anchorsLocalScale = scene.Origin == null && i == 1 && j == scaleAxis;
                var fixedGauge = controlCount == 0 && (anchorsFirstPose || anchorsLocalScale);
                cameraIndices[i][j] = fixedGauge ? -1 : parameter++;
            }
        }

        var groups = new Dictionary<string, int>();
        var representatives = new List<int>();
        var focalIndices = new int[cameras.Count];
        for (var i = 0; i < cameras.Count; i++)
        {
            var key = $"{photos[i].Camera}:{photos[i].Width}:{photos[i].Height}:{photos[i].FocalPixels:G8}";
            if (!groups.TryGetValue(key, out var index))
            {
                index = parameter++;
                groups[key] = index;
                representatives.Add(i);
            }

            focalIndices[i] = index;
        }

        var radialIndex = parameter;
        var dimension = calibrate ? 9 : 7;
        if (calibrate)
        {
            if (groups.Count != 1 || controlCount != 0)
            {
                throw new EchoException("Radial calibration requires one camera group without survey constraints.", 5);
            }

            parameter += 2;
        }

        CameraIndices = cameraIndices;
        FocalIndices = focalIndices;
        FocalRepresentatives = representatives.ToArray();
        RadialIndex = radialIndex;
        Dimension = dimension;
        Count = parameter;
    }

    public int[][] CameraIndices
    {
        get;
    }
    public int[] FocalIndices
    {
        get;
    }
    public int[] FocalRepresentatives
    {
        get;
    }
    public int RadialIndex
    {
        get;
    }
    public int Dimension
    {
        get;
    }
    public int Count
    {
        get;
    }
}
