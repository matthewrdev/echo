namespace Echo.SceneSemantics;

public interface ISemanticModelProvider
{
    string FingerprintFor(SemanticModelKind kind);
    string? FindVerified(CancellationToken cancellation, SemanticModelKind kind = SemanticModelKind.Scene);
    string EnsureAvailable(CancellationToken cancellation, Action<string>? progress = null,
        SemanticModelKind kind = SemanticModelKind.Scene);
}
