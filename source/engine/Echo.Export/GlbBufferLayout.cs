namespace Echo.Export;

public sealed class GlbBufferLayout
{
    public GlbBufferLayout(int vertices, int faces, int textureLength, float[] minimum, float[] maximum)
    {
        Vertices = vertices;
        Faces = faces;
        TextureLength = textureLength;
        Minimum = minimum;
        Maximum = maximum;
    }

    public int Vertices
    {
        get;
    }
    public int Faces
    {
        get;
    }
    public int TextureLength
    {
        get;
    }
    public float[] Minimum
    {
        get;
    }
    public float[] Maximum
    {
        get;
    }
    public int UvOffset => checked(Vertices * 12);
    public int IndexOffset => checked(UvOffset + Vertices * 8);
    public int NormalOffset => checked(IndexOffset + Faces * 12);
    public int ImageOffset => checked(NormalOffset + Vertices * 12);
    public long BinaryLength => checked((ImageOffset + (long)TextureLength + 3) / 4 * 4);
}
