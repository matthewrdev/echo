using Echo.Models;
using Echo.Reconstruction;

namespace Echo.Tests;

internal sealed class CameraRegistrationFixture
{
    public Photo Photo { get; init; } = new();
    public CameraPose Truth { get; init; } = new();
    public List<Observation> Observations { get; } = [];
    public List<CloudPoint> Points { get; } = [];
    public List<ImagePair> Pairs { get; } = [];
}
