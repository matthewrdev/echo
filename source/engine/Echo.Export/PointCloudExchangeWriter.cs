using Echo.Geometry;

namespace Echo.Export;

public sealed class PointCloudExchangeWriter : IPointCloudExchangeWriter
{
    public void Write(string path, PointCloudExportFormat format, int count, IEnumerable<GeographicCloudPoint> points)
    {
        if (format == PointCloudExportFormat.Splat)
        {
            using var binary = new BinaryWriter(File.Create(path));
            foreach (var batch in points.Chunk(65536))
            {
                WriteSplats(binary, batch);
            }

            return;
        }

        using var writer = File.CreateText(path);
        switch (format)
        {
            case PointCloudExportFormat.Pts:
                writer.WriteLine(FormattableString.Invariant($"{count}"));
                foreach (var point in points)
                {
                    var p = point.Position;
                    writer.WriteLine(FormattableString.Invariant($"{p.X:R} {p.Y:R} {p.Z:R} 0 {point.Red} {point.Green} {point.Blue}"));
                }

                break;
            case PointCloudExportFormat.Xyz:
                foreach (var point in points)
                {
                    var p = point.Position;
                    writer.WriteLine(FormattableString.Invariant($"{p.X:R} {p.Y:R} {p.Z:R} {point.Red} {point.Green} {point.Blue}"));
                }

                break;
            case PointCloudExportFormat.Dxf:
                WriteDxf(writer, points);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    private void WriteSplats(BinaryWriter writer, GeographicCloudPoint[] batch)
    {
        var min = new V3(batch.Min(p => p.Position.X), batch.Min(p => p.Position.Y), batch.Min(p => p.Position.Z));
        var max = new V3(batch.Max(p => p.Position.X), batch.Max(p => p.Position.Y), batch.Max(p => p.Position.Z));
        var extent = Math.Max(1e-6, (max - min).Length);
        var keys = batch.Select(p => GaussianFitter.SortKey(p.Position, min, 65535 / extent)).ToArray();
        Array.Sort(keys, batch);
        var spacing = batch.Length == 1 ? 0.005 : extent / Math.Sqrt(batch.Length);
        for (var index = 0; index < batch.Length; index++)
        {
            var point = batch[index];
            var splat = GaussianFitter.Fit(batch, index, spacing);
            var normal = splat.Normal;
            var flat = normal.Length > 0.99;
            var w = flat ? Math.Sqrt((1 + normal.Z) / 2) : 1;
            writer.Write((float)point.Position.X);
            writer.Write((float)point.Position.Y);
            writer.Write((float)point.Position.Z);
            writer.Write(splat.Radius);
            writer.Write(splat.Radius);
            writer.Write(flat ? splat.Radius * 0.25f : splat.Radius);
            writer.Write(point.Red);
            writer.Write(point.Green);
            writer.Write(point.Blue);
            writer.Write((byte)220);
            writer.Write(Pack(w));
            writer.Write(Pack(-normal.Y / (2 * w)));
            writer.Write(Pack(normal.X / (2 * w)));
            writer.Write(Pack(0));
        }
    }

    private byte Pack(double component) => (byte)Math.Clamp(Math.Round(128 + component * 128), 0, 255);

    private void WriteDxf(TextWriter writer, IEnumerable<GeographicCloudPoint> points)
    {
        writer.Write("0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1018\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n");
        foreach (var point in points)
        {
            var p = point.Position;
            var colour = (point.Red << 16) | (point.Green << 8) | point.Blue;
            writer.Write(FormattableString.Invariant($"0\nPOINT\n100\nAcDbEntity\n8\n0\n420\n{colour}\n100\nAcDbPoint\n10\n{p.X:R}\n20\n{-p.Z:R}\n30\n{p.Y:R}\n"));
        }

        writer.Write("0\nENDSEC\n0\nEOF\n");
    }
}
