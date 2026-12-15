using Echo.Models;
using Echo.Reconstruction;

namespace Echo.Pipeline.Alignment;

internal static class RadialCalibrationPolicy
{
    public static bool CanFit(ProjectData project, ReconstructionScene scene)
    {
        var enoughEvidence = scene.Cameras.Count >= 12 && scene.Bundle is { Tracks: >= 1000, FinalMedianError: > 0 };
        if (!enoughEvidence || project.Hints.Any(hint => hint.Enabled && hint.Pixel != null))
        {
            return false;
        }

        var photos = project.Images.ToDictionary(photo => photo.Id);
        var first = photos[scene.Cameras[0].ImageId];
        var unknown = string.IsNullOrWhiteSpace(first.Camera) || first.Camera == "Unknown camera";
        if (unknown || first.FocalPixels <= 0)
        {
            return false;
        }

        foreach (var camera in scene.Cameras)
        {
            var photo = photos[camera.ImageId];
            var sameFormat = first.Width == photo.Width && first.Height == photo.Height;
            var sameLens = first.Camera == photo.Camera && first.FocalPixels == photo.FocalPixels;
            if (!sameFormat || !sameLens || camera.FocalPixels <= 0)
            {
                return false;
            }
        }

        return true;
    }

    public static LensCalibration? Assess(Photo photo, ReconstructionScene established, ReconstructionScene candidate, RadialLens lens)
    {
        var focal = candidate.Cameras[0].FocalPixels;
        var radius = .25 * ((double)photo.Width * photo.Width + (double)photo.Height * photo.Height) / (focal * focal);
        var improves = candidate.Bundle is { AcceptedIterations: > 0 } report
            && report.FinalUntrimmedMedianError < .95 * established.Bundle!.FinalUntrimmedMedianError;
        if (!improves || !lens.IsPlausible(radius))
        {
            return null;
        }

        var support = AlignmentRecoveryEvaluator.Evaluate(established, candidate);
        if (support.EstablishedObservations == 0 || support.RetainedObservations < .95 * support.EstablishedObservations)
        {
            return null;
        }

        return new LensCalibration
        {
            Width = photo.Width,
            Height = photo.Height,
            FocalPixels = focal,
            RectifiedFocalPixels = focal * lens.MaximumScale(radius),
            Lens = lens
        };
    }
}
