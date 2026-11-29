namespace Echo.Models;

public sealed class TextureRestorationPainting
{
    public string AlignmentArtifact { get; set; } = "";
    public List<TextureRestorationStroke> Strokes { get; set; } = [];

    public void Validate()
    {
        var validStrokes = Strokes != null && Strokes.All(stroke => stroke != null);
        if (string.IsNullOrWhiteSpace(AlignmentArtifact) || !validStrokes)
        {
            throw new EchoException("Photo restoration needs a saved alignment and an array of strokes.", 2);
        }

        foreach (var stroke in Strokes!)
        {
            stroke.Validate();
        }
    }

    public void ValidateAlignment(string alignment)
    {
        Validate();
        if (Strokes.Count > 0 && !string.Equals(AlignmentArtifact, alignment, StringComparison.Ordinal))
        {
            throw new EchoException("Photo restoration belongs to another alignment. Clear or repaint the restoration strokes for this run.", 2);
        }
    }
}
