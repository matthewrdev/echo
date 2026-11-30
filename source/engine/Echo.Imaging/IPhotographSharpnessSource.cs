using Echo.Models;

namespace Echo.Imaging;

public interface IPhotographSharpnessSource
{
    PhotographSharpnessMap Read(string path, CancellationToken cancellation);
}
