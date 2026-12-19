using Echo.Models;
using Echo.Geometry;

namespace Echo.Optimization;

internal sealed class BundleCameraConstraints
{
    private readonly Evaluation evaluation = new();
    private readonly List<CameraPose> cameras;
    private readonly Photo[] photos;
    private readonly BundleCameraPriors priors;
    private readonly bool usePositionPriors;
    private readonly List<BundleControlObservation> control;

    public BundleCameraConstraints(ProjectData project, ReconstructionScene scene, BundleCameraPriors priors,
        IReadOnlySet<string>? groundControlIds)
    {
        this.priors = priors;
        photos = priors.Photos;
        cameras = scene.Cameras;
        control = BuildControlObservations(project, scene, groundControlIds);
        usePositionPriors = scene.Origin != null && control.Count == 0;
    }

    public Photo[] Photos => photos;

    public BundleParameterLayout Layout(ReconstructionScene scene, bool calibrate) =>
        new(scene, photos, priors.HasPreciseReference, control.Count, calibrate);

    public double AddCost(double cost, BundleParameterLayout layout)
    {
        if (usePositionPriors)
        {
            cost = priors.AddCost(cost);
        }

        foreach (var observation in control)
        {
            var ci = observation.Camera;
            var projected = CameraGeometry.ProjectPoint(photos[ci], cameras[ci], observation.Position);
            if (projected == null)
            {
                cost += 100000;
                continue;
            }

            var scale = 1000.0 / photos[ci].Width;
            var dx = (observation.Pixel[0] - projected.Value.X) * scale;
            var dy = (observation.Pixel[1] - projected.Value.Y) * scale;
            var error = Math.Sqrt(dx * dx + dy * dy);
            cost += 4 * (error < 3 ? error * error : 6 * error - 9);
        }

        foreach (var i in layout.FocalRepresentatives)
        {
            var log = Math.Log(cameras[i].FocalPixels / photos[i].FocalPixels);
            cost += log * log * 100;
        }

        return cost;
    }

    public void Accumulate(BundleParameterLayout layout, double[] h, double[] b)
    {
        var cameraIndices = layout.CameraIndices;
        var focalIndices = layout.FocalIndices;
        var parameter = layout.Count;
        var dimension = layout.Dimension;
        Span<int> indices = stackalloc int[dimension];
        Span<double> ju = stackalloc double[dimension];
        Span<double> jv = stackalloc double[dimension];

        if (usePositionPriors)
        {
            priors.Accumulate(layout, h, b);
        }

        foreach (var observation in control)
        {
            var ci = observation.Camera;
            if (!evaluation.Project(new PreparedBundleCamera(photos[ci], cameras[ci]), observation.Position))
            {
                continue;
            }

            var scale = 1000.0 / photos[ci].Width;
            var ru = (observation.Pixel[0] - evaluation.U) * scale;
            var rv = (observation.Pixel[1] - evaluation.V) * scale;
            var weight = 4 * Math.Min(1, 3 / Math.Max(Math.Sqrt(ru * ru + rv * rv), 1e-9));
            cameraIndices[ci].AsSpan().CopyTo(indices);
            indices[6] = focalIndices[ci];
            for (var j = 0; j < 6; j++)
            {
                ju[j] = evaluation.CameraU[j] * scale;
                jv[j] = evaluation.CameraV[j] * scale;
            }

            ju[6] = evaluation.FocalU * scale;
            jv[6] = evaluation.FocalV * scale;
            for (var row = 0; row < indices.Length; row++)
            {
                var index = indices[row];
                b[index] += weight * (ju[row] * ru + jv[row] * rv);
                for (var column = 0; column < indices.Length; column++)
                {
                    h[indices[column] * parameter + index] += weight * (ju[row] * ju[column] + jv[row] * jv[column]);
                }
            }
        }

        foreach (var ci in layout.FocalRepresentatives)
        {
            var group = focalIndices[ci];
            h[group * parameter + group] += 100;
            b[group] -= Math.Log(cameras[ci].FocalPixels / photos[ci].FocalPixels) * 100;
        }
    }

    private List<BundleControlObservation> BuildControlObservations(ProjectData project, ReconstructionScene scene,
        IReadOnlySet<string>? groundControlIds)
    {
        if (groundControlIds is not { Count: > 0 } || scene.Origin == null)
        {
            return [];
        }

        var indices = new Dictionary<string, int>(scene.Cameras.Count, StringComparer.Ordinal);
        for (var index = 0; index < scene.Cameras.Count; index++)
        {
            indices.Add(scene.Cameras[index].ImageId, index);
        }

        var result = new List<BundleControlObservation>();
        foreach (var hint in project.Hints)
        {
            var selected = hint.Enabled && hint.Type == "ground-control" && groundControlIds.Contains(hint.Id);
            if (!selected)
            {
                continue;
            }

            var position = CameraGeometry.ToLocal(hint.Position!, scene.Origin);
            result.Add(new BundleControlObservation(indices[hint.ImageId], position, hint.Pixel!));
            result.Add(new BundleControlObservation(indices[hint.OtherImageId!], position, hint.OtherPixel!));
        }

        return result;
    }
}
