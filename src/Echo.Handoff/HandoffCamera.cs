namespace Echo.Handoff;

public sealed class HandoffCamera
{
    public string ImageId { get; set; } = "";
    public double[] Centre { get; set; } = [];
    public double[] Rotation { get; set; } = [];
}
