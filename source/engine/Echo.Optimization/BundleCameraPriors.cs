using Echo.Models;
using Echo.Geometry;

namespace Echo.Optimization;

internal sealed class BundleCameraPriors
{
    private const double PriorWeight = 1.0 / 100;
    private readonly List<CameraPose> cameras;
    private readonly Photo[] photos;
    private readonly V3[] initial;
    private readonly BundlePositionAccuracy?[] precisePositions;

    public BundleCameraPriors(ProjectData project, ReconstructionScene scene)
    {
        cameras = scene.Cameras;
        var imageLookup = new Dictionary<string, Photo>(project.Images.Count, StringComparer.Ordinal);
        foreach (var photo in project.Images)
        {
            imageLookup.Add(photo.Id, photo);
        }

        photos = new Photo[cameras.Count];
        initial = new V3[cameras.Count];
        precisePositions = new BundlePositionAccuracy?[cameras.Count];
        for (var i = 0; i < cameras.Count; i++)
        {
            photos[i] = imageLookup[cameras[i].ImageId];
            initial[i] = new V3(cameras[i].Centre);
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
                initial[i] = CameraGeometry.ToLocal(position, scene.Origin);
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

        HasPreciseReference = precisePositions.Count(position => position != null) >= 3;
    }

    public Photo[] Photos => photos;
    public V3[] InitialCentres => initial;
    public bool HasPreciseReference
    {
        get;
    }

    public double AddCost(double cost)
    {
        for (var i = HasPreciseReference ? 0 : 1; i < cameras.Count; i++)
        {
            if (precisePositions[i] is { } accuracy)
            {
                var delta = new V3(cameras[i].Centre) - initial[i];
                cost += accuracy.HorizontalWeight * (delta.X * delta.X + delta.Z * delta.Z)
                    + accuracy.VerticalWeight * delta.Y * delta.Y;
            }
            else if (photos[i].Gps != null && i > 0)
            {
                var distance = (new V3(cameras[i].Centre) - initial[i]).Length;
                cost += distance * distance * PriorWeight;
            }
        }

        return cost;
    }

    public void Accumulate(BundleParameterLayout layout, double[] h, double[] b)
    {
        for (var i = HasPreciseReference ? 0 : 1; i < cameras.Count; i++)
        {
            var accuracy = precisePositions[i];
            if (accuracy == null && (photos[i].Gps == null || i == 0))
            {
                continue;
            }

            var delta = initial[i] - new V3(cameras[i].Centre);
            for (var axis = 0; axis < 3; axis++)
            {
                var index = layout.CameraIndices[i][axis];
                if (index < 0)
                {
                    continue;
                }

                var weight = (axis == 1 ? accuracy?.VerticalWeight : accuracy?.HorizontalWeight) ?? PriorWeight;
                h[index * layout.Count + index] += weight;
                var displacement = axis switch
                {
                    0 => delta.X,
                    1 => delta.Y,
                    _ => delta.Z
                };
                b[index] += displacement * weight;
            }
        }
    }
}
