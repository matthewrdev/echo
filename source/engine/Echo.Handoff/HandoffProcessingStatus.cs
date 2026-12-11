namespace Echo.Handoff;

public sealed record HandoffProcessingStatus(string ProjectId, string JobId, string State, string Stage, string Message, string? RunId = null);
