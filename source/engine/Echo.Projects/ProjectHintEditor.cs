using Echo.Models;

namespace Echo.Projects;

internal static class ProjectHintEditor
{
    public static void Apply(ProjectData project, List<Hint> hints)
    {
        foreach (var hint in hints)
        {
            if (!project.Images.Any(i => i.Id == hint.ImageId))
            {
                throw new EchoException("Hint references an unknown image.", 2);
            }

            var surveyPoint = hint.Type is "ground-control" or "survey-check";
            if (!surveyPoint && hint.Type is not ("camera" or "overlap" or "tie"))
            {
                throw new EchoException("Hint types: camera, overlap, tie, ground-control, survey-check.", 2);
            }

            hint.Position?.Validate();
            if (surveyPoint && hint.Position?.Altitude == null)
            {
                throw new EchoException("Survey points need a measured geographic position and ellipsoidal height.", 2);
            }
            if (hint.Attitude != null && !new[]
            {
                hint.Attitude.Yaw,
                hint.Attitude.Pitch,
                hint.Attitude.Roll
            }.All(double.IsFinite))
            {
                throw new EchoException("Non-finite attitude.", 2);
            }

            if (hint.VerticalUncertaintyMetres is { } vertical)
            {
                var hasPosition = hint.Type == "camera" && hint.Position?.Altitude != null;
                var hasAccuracy = double.IsFinite(vertical) && vertical > 0;
                if (!hasPosition || !hasAccuracy)
                {
                    throw new EchoException("Vertical uncertainty requires a camera position with an altitude and a positive uncertainty.", 2);
                }
            }

            var emptyCameraHint = hint.Type == "camera"
                && hint.Position == null
                && hint.Attitude == null;
            if (emptyCameraHint)
            {
                throw new EchoException("Camera hint needs position or attitude.", 2);
            }

            if (surveyPoint || hint.Type is "overlap" or "tie")
            {
                if (hint.OtherImageId == hint.ImageId || !project.Images.Any(i => i.Id == hint.OtherImageId))
                {
                    throw new EchoException("Hint needs a different second image.", 2);
                }

                if (surveyPoint || hint.Type == "tie")
                {
                    ValidatePixel(hint.Pixel, project.Images.Single(i => i.Id == hint.ImageId));
                    ValidatePixel(hint.OtherPixel, project.Images.Single(i => i.Id == hint.OtherImageId));
                }
            }

            project.Hints.RemoveAll(h => h.Id == hint.Id);
            project.Hints.Add(hint);
        }
    }

    private static void ValidatePixel(double[]? pixel, Photo photo)
    {
        if (pixel is not { Length: 2 } || !pixel.All(double.IsFinite))
        {
            throw new EchoException("Tie points use pixels in the normalised full-resolution image.", 2);
        }

        var outsideImage = pixel[0] < 0
            || pixel[1] < 0
            || pixel[0] >= photo.Width
            || pixel[1] >= photo.Height;
        if (outsideImage)
        {
            throw new EchoException("Tie points use pixels in the normalised full-resolution image.", 2);
        }
    }
}
