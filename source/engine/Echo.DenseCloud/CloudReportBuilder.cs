using Echo.Models;

namespace Echo.DenseCloud;

public static class CloudReportBuilder
{
    public static DenseCloudReport Create(DenseCloudData cloud)
    {
        var stride = Math.Max(1, cloud.Samples.Count / 40000);
        return Create(cloud, cloud.Samples, stride);
    }

    internal static DenseCloudReport Create(DenseCloudData cloud, IList<DenseSample> samples, int stride = 1)
    {
        var report = new DenseCloudReport
        {
            InputSamples = cloud.InputSamples,
            RetainedSamples = cloud.Samples.Count,
            ImageIds = cloud.ImageIds
        };
        for (var i = 0; i < samples.Count; i += stride)
        {
            var point = samples[i];
            report.Preview.Add(new CloudPoint
            {
                Position = [point.X, point.Y, point.Z],
                ImageA = cloud.ImageIds[point.View],
                Error = 1 - point.Confidence,
                Colour = [point.Red, point.Green, point.Blue]
            });
        }

        return report;
    }
}
