using Echo.Models;
using SkiaSharp;
using Echo.Projects;

namespace Echo.Handoff;

public sealed class HandoffPhotos : IHandoffPhotos
{
    private readonly IProjectStoreFactory stores;

    public HandoffPhotos(IProjectStoreFactory stores)
    {
        this.stores = stores;
    }

    public HandoffPhotoCatalog Catalog(string project, string projectId)
    {
        var store = stores.Open(project);
        var data = Load(store, projectId);
        if (data.Images.Count > 10000)
        {
            throw new EchoException("Choose a project with at most 10,000 photographs for mobile import.", 2);
        }

        return new HandoffPhotoCatalog
        {
            ProjectId = data.Id,
            Photos = data.Images.Where(photo => !photo.Discarded).Select(photo => Describe(store, photo)).ToArray()
        };
    }

    public byte[] Thumbnail(string project, string projectId, string imageId)
    {
        using var source = SKBitmap.Decode(Original(project, projectId, imageId))
            ?? throw new EchoException("Photo thumbnail unavailable.", 2);
        var scale = Math.Min(1, 240.0 / Math.Max(source.Width, source.Height));
        using var resized = source.Resize(new SKImageInfo(Math.Max(1, (int)(source.Width * scale)),
            Math.Max(1, (int)(source.Height * scale))), SKSamplingOptions.Default)
            ?? throw new EchoException("Photo thumbnail unavailable.", 2);
        using var encoded = resized.Encode(SKEncodedImageFormat.Jpeg, 75);
        return encoded.ToArray();
    }

    public string Original(string project, string projectId, string imageId)
    {
        var store = stores.Open(project);
        var photo = Load(store, projectId).Images.FirstOrDefault(photo => photo.Id == imageId && !photo.Discarded)
            ?? throw new EchoException("This photograph is not in the paired project.", 2);
        return OriginalPath(store, photo);
    }

    private ProjectData Load(IProjectStore store, string projectId)
    {
        var data = store.Load();
        if (data.Id != projectId)
        {
            throw new EchoException("The desktop project changed. Pair again.", 6);
        }

        return data;
    }

    private HandoffOriginalPhoto Describe(IProjectStore store, Photo photo)
    {
        long bytes = 0;
        string? reason = null;
        try
        {
            bytes = new FileInfo(OriginalPath(store, photo)).Length;
        }
        catch (Exception error) when (error is EchoException or IOException or UnauthorizedAccessException)
        {
            reason = error.Message;
        }

        return new HandoffOriginalPhoto
        {
            Id = photo.Id,
            Name = photo.Name,
            Sets = photo.Sets,
            Sha256 = photo.Hash,
            Extension = Path.GetExtension(photo.Name).TrimStart('.').ToLowerInvariant(),
            Bytes = bytes,
            UnavailableReason = reason
        };
    }

    private string OriginalPath(IProjectStore store, Photo photo)
    {
        var extension = Path.GetExtension(photo.Name).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".heic" or ".heif"))
        {
            throw new EchoException("Mobile import supports JPEG, PNG and HEIC originals.", 2);
        }

        if (photo.Id.Length != 20 || photo.Id.Any(character => !char.IsAsciiHexDigitLower(character)))
        {
            throw new EchoException("Invalid photograph identifier.", 2);
        }

        var sources = store.PathFor("sources");
        var path = Path.Combine(sources, photo.Id + ".original" + extension);
        if (!File.Exists(path))
        {
            throw new EchoException("Original unavailable. Reimport this photo on your Mac.", 2);
        }

        if ((File.GetAttributes(sources) & FileAttributes.ReparsePoint) != 0
            || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new EchoException("Linked originals cannot be transferred.", 2);
        }

        var size = new FileInfo(path).Length;
        if (size <= 0 || size > HandoffImporter.MaximumPhotoBytes)
        {
            throw new EchoException("Mobile import supports photos up to 40 MB.", 2);
        }

        return path;
    }
}
