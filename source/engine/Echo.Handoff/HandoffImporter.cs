using System.Security.Cryptography;
using System.Threading.Channels;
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

    public async Task<HandoffReceipt> ReceiveAsync(ChannelWriter<HandoffUpload> writer, Stream content, long length, string hash,
        string extension, string captureSet, CancellationToken cancellation, Action<int>? receivedBytes = null)
    {
        Validate(length, hash, extension, captureSet);
        var directory = Directory.CreateTempSubdirectory("echo-handoff-");
        try
        {
            var path = Path.Combine(directory.FullName, hash + "." + extension);
            await WritePhotoAsync(path, content, length, hash, cancellation, receivedBytes);
            cancellation.ThrowIfCancellationRequested();
            var entry = new PhotoImportEntry(path, "Mobile " + captureSet);
            var upload = new HandoffUpload(new VerifiedPhotoImport(entry, hash));
            await writer.WriteAsync(upload, cancellation);
            // Once queued, keep the file alive even if the phone disconnects during import.
            return await upload.Completion.Task;
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    public HandoffReceived Received(string project, string projectId, string captureSet)
    {
        var data = stores.Open(project).Load();
        if (data.Id != projectId)
        {
            throw new EchoException("The destination project changed. Close the receiver and pair again.", 6);
        }

        var set = "Mobile " + captureSet;
        var hashes = data.Images.Where(photo => photo.Sets.Contains(set)).Select(photo => photo.Hash).ToArray();
        return new HandoffReceived(data.Id, hashes);
    }

    public async Task ImportAsync(string project, string projectId, ChannelReader<HandoffUpload> reader)
    {
        while (await reader.WaitToReadAsync())
        {
            // Drain the uploads that finished while the previous batch was decoding.
            var batch = new List<HandoffUpload>();
            while (reader.TryRead(out var upload))
            {
                batch.Add(upload);
            }

            try
            {
                var store = stores.Open(project);
                using var runLease = store.Lock("run");
                var saved = store.ImportVerified(projectId, batch.Select(item => item.Photo).ToArray());
                for (var index = 0; index < batch.Count; index++)
                {
                    var photo = saved[index];
                    batch[index].Completion.SetResult(new HandoffReceipt
                    {
                        ProjectId = projectId,
                        ImageId = photo.Id,
                        Sha256 = photo.Hash
                    });
                }
            }
            catch (Exception error)
            {
                foreach (var item in batch)
                {
                    item.Completion.TrySetException(error);
                }
            }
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

    private async Task WritePhotoAsync(string path, Stream content, long length, string expectedHash,
        CancellationToken cancellation, Action<int>? receivedBytes)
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

            receivedBytes?.Invoke(count);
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
