namespace Echo.Handoff;

public interface IHandoffVertexReader
{
    List<double[]> Read(string path, string stage, CancellationToken cancellation);
}
