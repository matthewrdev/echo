using Echo.Models;
using Echo.Geometry;

namespace Echo.Optimization;

internal static class BundleSceneWriter
{
    public static void Finish(ReconstructionScene scene, List<Track> tracks, Photo[] photos,
        RadialLens lens, double[] residuals, SchurEliminator eliminator, CameraState[] initial,
        BundleReport report, CancellationToken cancellation)
    {
        var cameras = scene.Cameras;
        BundleResiduals.MeasureErrors(tracks, photos, cameras, lens, residuals, cancellation);
        // Keep residuals in observation order for trimming and scene output.
        var sorted = eliminator.Scratch(residuals.Length);
        if (sorted.Length < residuals.Length)
        {
            sorted = GC.AllocateUninitializedArray<double>(residuals.Length);
        }

        residuals.AsSpan().CopyTo(sorted);
        report.FinalUntrimmedMedianError = BundleResiduals.Median(sorted);
        var retained = BundleResiduals.TrimTracks(tracks, residuals);
        if (tracks.Count < 20)
        {
            throw new EchoException("Joint refinement left too few consistent tracks. Inspect matching and supply stronger overlap.", 5);
        }

        report.Tracks = tracks.Count;
        report.Observations = tracks.Sum(t => t.Observations.Count);
        residuals.AsSpan(0, retained).CopyTo(sorted);
        report.FinalMedianError = BundleResiduals.Median(sorted[..retained]);
        report.MaximumCameraMovementMetres = cameras.Select((c, i) => (new V3(c.Centre) - new V3(initial[i].Centre)).Length).Max();
        foreach (var camera in cameras)
        {
            camera.Source += "; joint bundle adjustment";
        }

        Update(scene, tracks, photos, lens, residuals);
    }

    public static void Update(ReconstructionScene scene, List<Track> tracks, Photo[] photos, RadialLens lens, double[]? errors = null)
    {
        scene.Points.Clear();
        var visible = new List<Observation>();
        var visibleErrors = new List<double>();
        var offset = 0;
        foreach (var track in tracks)
        {
            visible.Clear();
            visibleErrors.Clear();
            foreach (var observation in track.Observations)
            {
                var error = errors == null ? BundleResiduals.Error(track.Point, observation, photos, scene.Cameras, lens) : errors[offset++];
                if (error < 4)
                {
                    visible.Add(observation);
                    visibleErrors.Add(error);
                }
            }

            if (visible.Count < 3)
            {
                continue;
            }

            var a = visible[0];
            for (var index = 1; index < visible.Count; index++)
            {
                var b = visible[index];
                scene.Points.Add(new CloudPoint
                {
                    Position = track.Point.Array,
                    ImageA = photos[a.Camera].Id,
                    ImageB = photos[b.Camera].Id,
                    PixelA = a.Pixel,
                    PixelB = b.Pixel,
                    Error = visibleErrors[index] * photos[b.Camera].Width / 1000
                });
            }
        }
    }
}
