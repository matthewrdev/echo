namespace Echo.Pipeline.Exporting;

public interface IModelLodExporter
{
    void Write(string directory, TexturedRunMesh source, IReadOnlyList<int> triangleBudgets,
        bool validate, CancellationToken cancellation);
}
