using Echo.Models;

namespace Echo.Mobile;

public interface IMobilePerformanceTraceWriter
{
    void Write(string directory, PerformanceTraceDocument document);
}
