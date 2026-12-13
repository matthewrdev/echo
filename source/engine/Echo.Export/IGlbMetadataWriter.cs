namespace Echo.Export;

public interface IGlbMetadataWriter
{
    void Write(string source, string destination, EchoGlbMetadata? metadata);
}
