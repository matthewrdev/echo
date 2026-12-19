using Echo.Export;
using Echo.Geometry;
using Echo.Meshing;
using Echo.Models;

namespace Echo.Cli.Commands.Export;

public sealed class DefaultCameraCommand : ICliCommand
{
    private readonly ITexturedGlbReader reader;
    private readonly IMeshRaycasterFactory raycasters;
    private readonly ICommandOutput output;

    public DefaultCameraCommand(ITexturedGlbReader reader, IMeshRaycasterFactory raycasters, ICommandOutput output)
    {
        this.reader = reader;
        this.raycasters = raycasters;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["default-camera"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("default-camera", "default-camera FILE", "Compute a camera location and visible focal point for a static GLB in Z-up coordinates.")
    ];

    public int Execute(Arguments arguments)
    {
        if (arguments.Words.Count != 2 || arguments.Options.Keys.Any(key => key != "json"))
        {
            throw new EchoException("Use default-camera FILE.", 2);
        }

        var mesh = reader.Read(arguments.RequiredWord(1), default).Mesh;
        var minimum = new V3(mesh.Vertices[0]);
        var maximum = minimum;
        foreach (var vertex in mesh.Vertices)
        {
            minimum = new V3(Math.Min(minimum.X, vertex[0]), Math.Min(minimum.Y, vertex[1]), Math.Min(minimum.Z, vertex[2]));
            maximum = new V3(Math.Max(maximum.X, vertex[0]), Math.Max(maximum.Y, vertex[1]), Math.Max(maximum.Z, vertex[2]));
        }

        var normal = default(V3);
        foreach (var face in mesh.Faces)
        {
            var a = new V3(mesh.Vertices[face[0]]);
            var b = new V3(mesh.Vertices[face[1]]);
            var c = new V3(mesh.Vertices[face[2]]);
            normal += (b - a).Cross(c - a);
        }

        var center = (minimum + maximum) * 0.5;
        var extent = maximum - minimum;
        var radius = Math.Max(extent.X, Math.Max(extent.Y, extent.Z)) * 0.5;
        var direction = normal.Length < 2e-6 ? new V3(0, 1, 0) : normal.Unit;
        var distance = radius < 1e-4 ? 3 : Math.Max(radius * 3, 0.5);
        var camera = center + direction * distance;
        using var rays = raycasters.Create(mesh, default);
        var focal = rays.FirstHit(camera, direction * -1)?.Position ?? center;

        // Preserve the Z-up sidecar convention used by the existing capture tools.
        output.Write(new
        {
            camera_location = new[] { camera.X, -camera.Z, camera.Y },
            focal_point = new[] { focal.X, -focal.Z, focal.Y }
        });
        return 0;
    }
}
