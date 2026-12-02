using Echo.Imaging;
using Echo.Models;

namespace Echo.Tests;

internal sealed class DelegatePhotographSharpnessSource : IPhotographSharpnessSource
{
    private readonly Func<string, CancellationToken, PhotographSharpnessMap> read;

    public DelegatePhotographSharpnessSource(Func<string, CancellationToken, PhotographSharpnessMap> read)
    {
        this.read = read;
    }

    public PhotographSharpnessMap Read(string path, CancellationToken cancellation) => read(path, cancellation);
}
