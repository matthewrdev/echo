using System.Text.Json;
using Echo.Resources;
using Echo.Infrastructure;
using Echo.Imaging;
using Echo.Metadata;
using Echo.Models;
using SkiaSharp;

namespace Echo.Projects;

internal sealed class PhotoImportPreparer : IPhotoImportPreparer
{
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec jsonCodec;
    private readonly IMetadataReader metadataReader;
    private readonly IRasterImageService rasterImageService;

    public PhotoImportPreparer(IFileOperations fileOperations,
        IJsonCodec jsonCodec,
        IMetadataReader metadataReader,
        IRasterImageService rasterImageService)
    {
        this.fileOperations = fileOperations;
        this.jsonCodec = jsonCodec;
        this.metadataReader = metadataReader;
        this.rasterImageService = rasterImageService;
    }

    public IEnumerable<PreparedPhotoImport> Prepare(IProjectPaths store, IReadOnlyList<PhotoImportEntry> entries,
        IReadOnlyDictionary<string, Photo> knownPhotos, IReadOnlyDictionary<string, string>? verifiedHashes)
    {
        // Bound decoded originals and rotation scratch. Only the caller commits
        // files and revisions, including when a later worker fails or is cancelled.
        var workers = ResourceSizing.Workers(entries.Count, 4, bytesPerWorker: 512L << 20,
            availableBytes: ResourceSizing.AvailableHostBytes() / 4);
        var staging = store.PathFor($"work/import-{Guid.NewGuid():N}");
        var pending = new Queue<Task<PreparedPhotoImport>>(workers);
        var scheduled = new HashSet<string>(knownPhotos.Keys, StringComparer.Ordinal);
        try
        {
            foreach (var entry in entries)
            {
                if (pending.Count == workers)
                {
                    yield return pending.Dequeue().GetAwaiter().GetResult();
                }

                // Start in manifest order so duplicate sets always use the first
                // photograph's metadata. Hash failures are published in order too.
                try
                {
                    var hash = verifiedHashes?[entry.Path] ?? fileOperations.HashFile(entry.Path);
                    if (scheduled.Add(hash))
                    {
                        var folder = Path.Combine(staging, Guid.NewGuid().ToString("N"));
                        pending.Enqueue(Task.Run(() =>
                        {
                            var image = ImportPhoto(entry.Path, hash, entry.Set, folder);
                            return new PreparedPhotoImport(entry, hash, folder, image);
                        }));
                    }
                    else
                    {
                        pending.Enqueue(Task.FromResult(new PreparedPhotoImport(entry, hash, staging, null)));
                    }
                }
                catch (Exception error)
                {
                    pending.Enqueue(Task.FromException<PreparedPhotoImport>(error));
                    break;
                }
            }

            while (pending.TryDequeue(out var job))
            {
                yield return job.GetAwaiter().GetResult();
            }
        }
        finally
        {
            foreach (Task job in pending)
            {
                job.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            }

            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    private Photo ImportPhoto(string path, string hash, string set, string folder)
    {
        var metadata = metadataReader.Read(path);
        using var bitmap = rasterImageService.Decode(path);
        var image = new Photo
        {
            Id = hash[..20],
            Hash = hash,
            Name = Path.GetFileName(path),
            Width = bitmap.Width,
            Height = bitmap.Height,
            Source = $"sources/{hash[..20]}.jpg",
            Preview = $"previews/{hash[..20]}.jpg",
            Metadata = metadata,
            Sets = [set],
            Camera = Text(metadata, "Model") ?? "Unknown camera",
            CapturedAt = Text(metadata, "DateTimeOriginal") ?? ""
        };
        var focal35 = Number(metadata, "FocalLengthIn35mmFormat");
        image.FocalPixels = focal35 is > 0 ? Math.Max(image.Width, image.Height) * focal35.Value / 36 : image.Width * .8660254;
        if (focal35 is > 0)
        {
            image.FocalSource = "EXIF 35mm equivalent (initial estimate; no distortion calibration)";
        }

        var lat = Number(metadata, "GPSLatitude");
        var lon = Number(metadata, "GPSLongitude");
        if (lat.HasValue && lon.HasValue)
        {
            image.Gps = new GeoPosition
            {
                Latitude = lat.Value,
                Longitude = lon.Value,
                Altitude = Number(metadata, "AbsoluteAltitude") ?? Number(metadata, "GPSAltitude")
            };
            image.Gps.AltitudeDatum = AltitudeReferenceResolver.Resolve(image.Gps, metadata).Datum;
        }

        var yaw = Number(metadata, "GimbalYawDegree");
        var pitch = Number(metadata, "GimbalPitchDegree");
        if (yaw.HasValue && pitch.HasValue)
        {
            image.Attitude = new Attitude
            {
                Yaw = yaw.Value,
                Pitch = pitch.Value,
                Roll = Number(metadata, "GimbalRollDegree") ?? 0
            };
        }
        else
        {
            image.Attitude = IPhoneCapturePose.Estimate(metadata);
        }

        var sidecar = path + ".echo.json";
        if (File.Exists(sidecar))
        {
            var supplied = jsonCodec.Read<Photo>(sidecar);
            image.Gps = supplied.Gps ?? image.Gps;
            image.Attitude = supplied.Attitude ?? image.Attitude;
            if (supplied.FocalPixels > 0)
            {
                image.FocalPixels = supplied.FocalPixels;
                image.FocalSource = "explicit sidecar";
            }
        }

        image.Gps?.Validate();
        var source = Path.Combine(folder, image.Source);
        image.SourceHash = rasterImageService.Save(bitmap, source, SKEncodedImageFormat.Jpeg) ?? fileOperations.HashFile(source);
        using var thumb = rasterImageService.Resize(bitmap, 480);
        rasterImageService.Save(thumb, Path.Combine(folder, image.Preview), SKEncodedImageFormat.Jpeg);
        // Each imported photo is a complete, restartable unit. Original bytes are retained separately.
        var original = Path.Combine(folder, PreparedPhotoImport.OriginalPath(image.Id, path));
        File.Copy(path, original, true);
        return image;
    }

    private string? Text(Dictionary<string, JsonElement> data, string key) => data.TryGetValue(key, out var v) ? v.ToString() : null;

    private double? Number(Dictionary<string, JsonElement> data, string key)
    {
        if (!data.TryGetValue(key, out var value))
        {
            return null;
        }

        var parsed = double.TryParse(value.ToString(),
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var number);
        return parsed && double.IsFinite(number) ? number : null;
    }
}
