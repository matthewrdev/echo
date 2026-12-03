using Echo.Infrastructure;
using Echo.Models;

namespace Echo.Pipeline.Artifacts;

public sealed class CheckpointPayloadCopier : ICheckpointPayloadCopier
{
    private readonly IFileOperations files;
    private readonly IJsonCodec json;

    public CheckpointPayloadCopier(IFileOperations files, IJsonCodec json)
    {
        this.files = files;
        this.json = json;
    }

    public void Copy(string source, string destination, CancellationToken cancellation, IReadOnlySet<string>? excludedFiles = null)
    {
        var artifact = json.Read<Artifact>(Path.Combine(source, "manifest.json"));
        foreach (var file in artifact.Files)
        {
            cancellation.ThrowIfCancellationRequested();
            if (file.Key == "processing.json" || excludedFiles?.Contains(file.Key) == true)
            {
                continue;
            }

            var target = Path.Combine(destination, file.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            files.CopyVerified(Path.Combine(source, file.Key), target, file.Value);
        }
    }
}
