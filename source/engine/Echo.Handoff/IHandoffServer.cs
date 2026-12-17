namespace Echo.Handoff;

public interface IHandoffServer
{
    Task RunAsync(string project, Action<HandoffPairing> ready, CancellationToken cancellation,
        Action<HandoffProgress>? progress = null);
}
