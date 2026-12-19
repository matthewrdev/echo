using Echo.Models;
using Echo.Geometry;

namespace Echo.Optimization;

internal sealed class BundleCameraConstraints
{
    private const double PriorWeight = 1.0 / 100;
    private readonly Evaluation evaluation = new();
    private readonly List<CameraPose> cameras;
    private readonly Photo[] photos;
    private readonly CameraState[] initial;
    private readonly BundlePositionAccuracy?[] precisePositions;
    private readonly bool hasPreciseReference;
    private readonly bool usePositionPriors;
    private readonly List<BundleControlObservation> control;

    public BundleCameraConstraints(ProjectData project, ReconstructionScene scene, IReadOnlySet<string>? groundControlIds)
    {
        cameras = scene.Cameras;
        var imageLookup = new Dictionary<string, Photo>(project.Images.Count, StringComparer.Ordinal);
        foreach (var photo in project.Images)
        {
            imageLookup.Add(photo.Id, photo);
        }

        photos = new Photo[cameras.Count];
        initial = new CameraState[cameras.Count];
        precisePositions = new BundlePositionAccuracy?[cameras.Count];
        for (var i = 0; i < cameras.Count; i++)
        {
            photos[i] = imageLookup[cameras[i].ImageId];
            initial[i] = new CameraState(cameras[i]);
            var position = photos[i].Gps;
            double? verticalUncertainty = null;
            foreach (var hint in project.Hints)
            {
                var applies = hint.Enabled && hint.Type == "camera" && hint.ImageId == photos[i].Id;
                if (applies && hint.Position != null)
                {
                    position = hint.Position;
                    verticalUncertainty = hint.VerticalUncertaintyMetres;
                }
            }

            if (scene.Origin != null && position != null)
            {
                initial[i] = initial[i] with
                {
                    Centre = CameraGeometry.ToLocal(position, scene.Origin).Array
                };
                var ellipsoidalFrame = GeographicCoordinates.HasEllipsoidalHeight(scene.Origin)
                    && GeographicCoordinates.HasEllipsoidalHeight(position);
                if (ellipsoidalFrame && verticalUncertainty is > 0)
                {
                    precisePositions[i] = new BundlePositionAccuracy(
                        1 / CameraGeometry.Square(Math.Max(.01, position.UncertaintyMetres)),
                        1 / CameraGeometry.Square(Math.Max(.01, verticalUncertainty.Value)));
                }
            }
        }

        for (var i = 0; i < cameras.Count; i++)
        {
            if (cameras[i].FocalPixels <= 0)
            {
                cameras[i].FocalPixels = photos[i].FocalPixels;
            }
        }

        control = BuildControlObservations(project, scene, groundControlIds);
        hasPreciseReference = precisePositions.Count(position => position != null) >= 3;
        usePositionPriors = scene.Origin != null && control.Count == 0;
    }

    public Photo[] Photos => photos;
    public CameraState[] Initial => initial;

    public BundleParameterLayout Layout(ReconstructionScene scene, bool calibrate) =>
        new(scene, photos, hasPreciseReference, control.Count, calibrate);

    public double AddCost(double cost, BundleParameterLayout layout)
    {
        if (usePositionPriors)
        {
            for (var i = hasPreciseReference ? 0 : 1; i < cameras.Count; i++)
            {
                if (precisePositions[i] is { } accuracy)
                {
                    var delta = new V3(cameras[i].Centre) - new V3(initial[i].Centre);
                    cost += accuracy.HorizontalWeight * (delta.X * delta.X + delta.Z * delta.Z)
                        + accuracy.VerticalWeight * delta.Y * delta.Y;
                }
                else if (photos[i].Gps != null && i > 0)
                {
                    cost += (new V3(cameras[i].Centre) - new V3(initial[i].Centre)).Length * (new V3(cameras[i].Centre) - new V3(initial[i].Centre)).Length * PriorWeight;
                }
            }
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
            for (var i = hasPreciseReference ? 0 : 1; i < cameras.Count; i++)
            {
                var accuracy = precisePositions[i];
                if (accuracy == null && (photos[i].Gps == null || i == 0))
                {
                    continue;
                }

                for (var axis = 0; axis < 3; axis++)
                {
                    var index = cameraIndices[i][axis];
                    if (index < 0)
                    {
                        continue;
                    }

                    var weight = (axis == 1 ? accuracy?.VerticalWeight : accuracy?.HorizontalWeight) ?? PriorWeight;
                    h[index * parameter + index] += weight;
                    b[index] += (initial[i].Centre[axis] - cameras[i].Centre[axis]) * weight;
                }
            }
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
