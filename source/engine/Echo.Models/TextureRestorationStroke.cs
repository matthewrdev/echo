namespace Echo.Models;

public sealed class TextureRestorationStroke
{
    public string SourceImageId { get; set; } = "";
    public double Strength { get; set; } = 1;
    public List<TextureBrushSample> Samples { get; set; } = [];

    public void Validate()
    {
        var validStrength = double.IsFinite(Strength) && Strength is > 0 and <= 1;
        var validSamples = Samples != null && Samples.Count > 0 && Samples.All(sample => sample != null);
        if (string.IsNullOrWhiteSpace(SourceImageId) || !validStrength || !validSamples)
        {
            throw new EchoException("Photo restoration needs a source photograph, strength above zero up to one, and brush samples.", 2);
        }

        foreach (var sample in Samples!)
        {
            sample.Validate();
        }
    }
}
