namespace Echo.Host;

public sealed record HostRequest(string Action, string? Id = null, HostJob? Job = null);
