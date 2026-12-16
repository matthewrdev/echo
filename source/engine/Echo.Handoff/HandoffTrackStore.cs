using System.Text.Json;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;

namespace Echo.Handoff;

public sealed class HandoffTrackStore : IHandoffTrackStore
{
    private readonly IFileOperations files;

    public HandoffTrackStore(IFileOperations files)
    {
        this.files = files;
    }

    public HandoffTrack? Read(IProjectStore store)
    {
        var file = new FileInfo(store.PathFor("planned-track.json"));
        if (file.LinkTarget != null)
        {
            throw new EchoException("A shared track must be stored inside the project.", 2);
        }

        if (!file.Exists)
        {
            return null;
        }

        if (file.Length > 4 * 1024 * 1024)
        {
            throw new EchoException("The planned track is too large to sync.", 2);
        }

        try
        {
            using var stream = file.OpenRead();
            var track = JsonSerializer.Deserialize<HandoffTrack>(stream, JsonSerializerOptions.Web)
                ?? throw new EchoException("Empty planned track.", 2);
            track.Validate();
            return track;
        }
        catch (JsonException)
        {
            throw new EchoException("Cannot read the planned track.", 2);
        }
    }

    public string Version(HandoffTrack? track)
    {
        return track == null ? "absent" : files.Hash(track);
    }

    public void Replace(IProjectStore store, string expectedVersion, HandoffTrack? track)
    {
        track?.Validate();
        if (Version(Read(store)) != expectedVersion)
        {
            throw new EchoException("The planned track changed during sync. Retry to merge changes.", 6);
        }

        var path = store.PathFor("planned-track.json");
        if (track == null)
        {
            File.Delete(path);
        }
        else
        {
            files.AtomicBytes(path, JsonSerializer.SerializeToUtf8Bytes(track, JsonSerializerOptions.Web));
        }
    }
}
