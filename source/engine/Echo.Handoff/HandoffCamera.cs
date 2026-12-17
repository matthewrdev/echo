namespace Echo.Handoff;

public sealed class HandoffCamera
{
    public string ImageId { get; set; } = "";
    public double[] Centre { get; set; } = [];
    public double[] Rotation { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? FocalPixels
    {
        get; set;
    }
}
