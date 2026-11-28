using System.Text.Json;
using System.Security.Cryptography;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Storage.Artifacts;

namespace Echo.Mobile;

public sealed class MobileProcessingCache : IMobileProcessingCache
{
    private readonly IBulkArtifactStore artifacts;
    private readonly IAtomicFileWriter files;

    public MobileProcessingCache(IBulkArtifactStore artifacts, IAtomicFileWriter files)
    {
        this.artifacts = artifacts;
        this.files = files;
    }

    public string FeatureKey(MobileAlignmentRequest request, MobilePhotoInput photo)
    {
        using var stream = File.OpenRead(Path.Combine(request.InputDirectory, photo.Id + ".gray"));
        var pixels = Convert.ToHexStringLower(SHA256.HashData(stream));
        return MobileCacheFingerprint.Feature(photo, request.Settings, pixels);
    }

    public T? Read<T>(MobileAlignmentRequest request, string key) where T : class
    {
        if (request.CacheDirectory == null)
        {
            return null;
        }

        try
        {
            return artifacts.Read<T>(Path.Combine(request.CacheDirectory, key + ".json"));
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException)
        {
            // A cache is optional. Interrupted or damaged artifacts are recomputed.
            return null;
        }
    }

    public void Write<T>(MobileAlignmentRequest request, string key, T value, CancellationToken cancellation) where T : class
    {
        cancellation.ThrowIfCancellationRequested();
        if (request.CacheDirectory != null)
        {
            Directory.CreateDirectory(request.CacheDirectory);
            var path = Path.Combine(request.CacheDirectory, key + ".json");
            if (File.Exists(path))
            {
                if (Read<T>(request, key) != null)
                {
                    return;
                }
                File.Delete(path);
            }
            artifacts.Write(path, value, cancellation);
        }
    }

    public MobileAlignmentCheckpoint? ReadAlignment(MobileAlignmentRequest request)
    {
        if (request.CacheDirectory == null)
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(Path.Combine(request.CacheDirectory, "alignment.json"));
            var checkpoint = JsonSerializer.Deserialize(stream, MobileJsonContext.Default.MobileAlignmentCheckpoint);
            var validKey = checkpoint?.SceneKey?.Length == 64
                && checkpoint.SceneKey.All(char.IsAsciiHexDigit);
            var validInputs = checkpoint?.Photos != null && checkpoint.PhotoOrder != null
                && checkpoint.PhotoOrder.Count == checkpoint.Photos.Count;
            return validKey && validInputs ? checkpoint : null;
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            return null;
        }
    }

    public void SaveAlignment(MobileAlignmentRequest request, MobileAlignmentCheckpoint checkpoint,
        ReconstructionScene scene, CancellationToken cancellation)
    {
        Write(request, checkpoint.SceneKey, scene, cancellation);
        cancellation.ThrowIfCancellationRequested();
        if (request.CacheDirectory != null)
        {
            files.AtomicWrite(Path.Combine(request.CacheDirectory, "alignment.json"), stream =>
                JsonSerializer.Serialize(stream, checkpoint, MobileJsonContext.Default.MobileAlignmentCheckpoint));
        }
    }
}
