namespace Echo.Handoff;

public sealed record HandoffDem(string ProjectId, string SourceId, string Name, string VerticalDatum, string Attribution,
    int Columns, int Rows, double West, double North, double LongitudeStep, double LatitudeStep, byte[] Samples);
