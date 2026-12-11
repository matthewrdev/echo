using System.Text.Json;
using Echo.Imaging;
using Echo.Metadata;
using Echo.Models;
using Echo.Projects;

namespace Echo.Mobile;

public sealed class MobilePhotoSubsetPlanner : IMobilePhotoSubsetPlanner
{
    private readonly IMetadataReader metadata;
    private readonly IRasterImageService images;
    private readonly IPhotoDeduplicator deduplicator;

    public MobilePhotoSubsetPlanner(IMetadataReader metadata, IRasterImageService images, IPhotoDeduplicator deduplicator)
    {
        this.metadata = metadata;
        this.images = images;
        this.deduplicator = deduplicator;
    }

    public MobilePhotoSubsetResult Plan(MobilePhotoSubsetRequest request, CancellationToken cancellation)
    {
        if (request.Paths.Count is < 1 or > 500 || request.Paths.Distinct(StringComparer.Ordinal).Count() != request.Paths.Count)
        {
            throw new EchoException("Likeness sampling supports 1–500 distinct photos per preview.", 2);
        }

        request.Options.Validate();
        var photos = new List<Photo>();
        foreach (var path in request.Paths)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!Path.IsPathFullyQualified(path) || new FileInfo(path).Length > 40 * 1024 * 1024)
            {
                throw new EchoException("A sampling photo is missing, too large, or has an invalid path.", 2);
            }

            photos.Add(Read(path, photos.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        var plan = deduplicator.Plan(photos, request.Options, cancellation);
        var excluded = plan.Groups.SelectMany(group => group.Duplicates).Select(photo => photo.Id).ToHashSet();
        return new MobilePhotoSubsetResult
        {
            KeptPaths = photos.Where(photo => !excluded.Contains(photo.Id)).Select(photo => photo.Source).ToList(),
            AlgorithmVersion = plan.AlgorithmVersion,
            Explanation = plan.Scale?.Description ?? "Near-identical photos are grouped and the sharpest is retained."
        };
    }

    private Photo Read(string path, string id)
    {
        var fields = metadata.Read(path);
        using var bitmap = images.Decode(path);
        var photo = new Photo
        {
            Id = id,
            Source = path,
            Name = Path.GetFileName(path),
            Width = bitmap.Width,
            Height = bitmap.Height,
            Camera = Text(fields, "Model") ?? "Unknown camera",
            CapturedAt = Text(fields, "DateTimeOriginal") ?? ""
        };
        var focal35 = Number(fields, "FocalLengthIn35mmFormat");
        photo.FocalPixels = focal35 is > 0 ? Math.Max(photo.Width, photo.Height) * focal35.Value / 36 : photo.Width * .8660254;
        var latitude = Number(fields, "GPSLatitude");
        var longitude = Number(fields, "GPSLongitude");
        if (latitude.HasValue && longitude.HasValue)
        {
            photo.Gps = new GeoPosition
            {
                Latitude = latitude.Value,
                Longitude = longitude.Value,
                Altitude = Number(fields, "AbsoluteAltitude") ?? Number(fields, "GPSAltitude")
            };
            photo.Gps.AltitudeDatum = AltitudeReferenceResolver.Resolve(photo.Gps, fields).Datum;
            photo.Gps.Validate();
        }

        var yaw = Number(fields, "GimbalYawDegree");
        var pitch = Number(fields, "GimbalPitchDegree");
        photo.Attitude = yaw.HasValue && pitch.HasValue
            ? new Attitude { Yaw = yaw.Value, Pitch = pitch.Value, Roll = Number(fields, "GimbalRollDegree") ?? 0 }
            : IPhoneCapturePose.Estimate(fields);
        return photo;
    }

    private string? Text(Dictionary<string, JsonElement> fields, string key)
    {
        return fields.TryGetValue(key, out var value) ? value.ToString() : null;
    }

    private double? Number(Dictionary<string, JsonElement> fields, string key)
    {
        return double.TryParse(Text(fields, key), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;
    }
}
