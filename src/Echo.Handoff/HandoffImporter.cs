using System.Security.Cryptography;
using Echo.Models;
using Echo.Projects;

namespace Echo.Handoff;

public sealed class HandoffImporter : IHandoffImporter
{
    public const long MaximumPhotoBytes = 40 * 1024 * 1024;
    private readonly IProjectStoreFactory stores;

    public HandoffImporter(IProjectStoreFactory stores)
    {
        this.stores = stores;
    }

    public async Task<HandoffReceipt> ImportAsync(string project, string projectId, Stream content, long length, string hash,
        string extension, string captureSet, CancellationToken cancellation)
    {
        Validate(length, hash, extension, captureSet);
        var directory = Directory.CreateTempSubdirectory("echo-handoff-");
        try
        {
            var path = Path.Combine(directory.FullName, hash + "." + extension);
            await WritePhotoAsync(path, content, length, hash, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var store = stores.Open(project);
            // Import already deduplicates by original content hash and commits its journal
            // before returning. A lost response can therefore be retried safely.
            using var runLease = store.Lock("run");
            if (store.Load().Id != projectId)
            {
                throw new EchoException("The destination project changed. Close the receiver and pair again.", 6);
            }

            store.Import([new PhotoImportEntry(path, "Mobile " + captureSet)]);
            var saved = store.Load();
            var photo = saved.Images.Single(image => image.Hash == hash);
            return new HandoffReceipt { ProjectId = saved.Id, ImageId = photo.Id, Sha256 = hash };
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private void Validate(long length, string hash, string extension, string captureSet)
    {
        var invalidPhoto = length <= 0 || length > MaximumPhotoBytes
            || hash.Length != 64 || hash.Any(character => !char.IsAsciiHexDigitLower(character));
        var invalidSet = captureSet.Length is < 1 or > 100 || captureSet.Any(char.IsControl);
        if (invalidPhoto || invalidSet || extension is not ("jpg" or "jpeg" or "png" or "heic" or "heif"))
        {
            throw new EchoException("Invalid photo, checksum or capture set. Photos must be at most 40 MB.", 2);
        }
    }

    private async Task WritePhotoAsync(string path, Stream content, long length, string expectedHash, CancellationToken cancellation)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long received = 0;
        int count;
        while ((count = await content.ReadAsync(buffer, cancellation)) > 0)
        {
            received += count;
            if (received > length)
            {
                throw new EchoException("Photo exceeds its declared size.", 2);
            }

            hash.AppendData(buffer, 0, count);
            await file.WriteAsync(buffer.AsMemory(0, count), cancellation);
        }

        var actualHash = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (received != length || actualHash != expectedHash)
        {
            throw new EchoException("Photo transfer was incomplete or its checksum did not match. Retry the transfer.", 2);
        }
    }
}
