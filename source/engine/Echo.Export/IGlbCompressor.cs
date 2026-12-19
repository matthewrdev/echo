namespace Echo.Export;

public interface IGlbCompressor
{
    int Compress(string source, string destination, int? jpegQuality = null, bool preservePositions = false);
    int CompressRemesh(string source, string destination, int positionBits, bool exactPositions = false);
}
