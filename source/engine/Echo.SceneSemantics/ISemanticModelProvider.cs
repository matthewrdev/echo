namespace Echo.SceneSemantics;

public interface ISemanticModelProvider
{
    string Fingerprint
    {
        get;
    }
    string? FindVerified(CancellationToken cancellation);
    string EnsureAvailable(string directory, CancellationToken cancellation, Action<string>? progress = null);
}
