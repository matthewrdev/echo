namespace Echo.Export;

public interface ITexturedGlbReader
{
    TexturedGlb Read(string path, CancellationToken cancellation);
    TexturedGlb Combine(string path, int atlasSize, double? weldDistance);
    void WriteTriangles(string path, Stream destination, bool ignoreRotations);
}
