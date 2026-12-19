namespace Echo.Cli.Commands.Processing;

internal sealed class PreflightHistory
{
    public long? EstimatedArtifactBytes
    {
        get; set;
    }
    public double? EstimatedMilliseconds
    {
        get; set;
    }
    public int TraceCount
    {
        get; set;
    }
    public string? FailureRunId
    {
        get; set;
    }
    public string? Failure
    {
        get; set;
    }
    public string? Advice
    {
        get; set;
    }
}
