using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Echo.Infrastructure;
using Echo.Models;

namespace Echo.Mobile;

public sealed class MobilePerformanceTraceWriter : IMobilePerformanceTraceWriter
{
    private readonly IAtomicFileWriter files;
    private readonly JsonTypeInfo<PerformanceTraceDocument> metadata;

    public MobilePerformanceTraceWriter(IAtomicFileWriter files, JsonTypeInfo<PerformanceTraceDocument> metadata)
    {
        this.files = files;
        this.metadata = metadata;
    }

    public void Write(string directory, PerformanceTraceDocument document)
    {
        files.AtomicWrite(Path.Combine(directory, "performance-trace.json"),
            output => JsonSerializer.Serialize(output, document, metadata));
    }
}
