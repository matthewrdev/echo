namespace Echo.Models;

public interface IWorkPacing
{
    int LimitWorkers(int requested);
    void Checkpoint(CancellationToken cancellation);
}
