namespace Echo.Texturing.Charts;

internal sealed class TextureChartWorker
{
    public TextureLinearSystem Scratch { get; } = new(0);
    public TextureChartDiagnostics Diagnostics { get; } = new();
}
