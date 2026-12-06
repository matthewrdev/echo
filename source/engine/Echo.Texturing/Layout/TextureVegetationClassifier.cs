using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.SceneSemantics;

namespace Echo.Texturing.Layout;

public static class TextureVegetationClassifier
{
    public static bool[] Classify(ProjectData project, ReconstructionScene scene, Surface mesh,
        IReadOnlyDictionary<string, SemanticMap> semantics, CancellationToken cancellation)
    {
        if (mesh.SourceImages.Count != mesh.Faces.Count)
        {
            throw new ArgumentException("Texture classification requires one source photograph per triangle.", nameof(mesh));
        }

        var result = new bool[mesh.Faces.Count];
        var photos = project.Images.ToDictionary(photo => photo.Id);
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId);
        var geometry = new SurfaceGeometryReader(mesh);
        foreach (var group in Enumerable.Range(0, mesh.Faces.Count).GroupBy(face => mesh.SourceImages[face]))
        {
            cancellation.ThrowIfCancellationRequested();
            var hasPhotograph = photos.TryGetValue(group.Key, out var photo) && cameras.TryGetValue(group.Key, out _);
            if (!hasPhotograph || !semantics.TryGetValue(group.Key, out var map))
            {
                continue;
            }

            var projection = new CameraProjector(photo!, cameras[group.Key]);
            var vegetation = map.VegetationSamples.ToArray();
            var rock = map.RockSamples.ToArray();
            foreach (var index in group)
            {
                cancellation.ThrowIfCancellationRequested();
                var face = geometry.Face(index);
                var a = geometry.Vertex(face.A);
                var b = geometry.Vertex(face.B);
                var c = geometry.Vertex(face.C);
                var inset = (a + b + c) / 6;
                // Classify the material actually baked into this triangle. The
                // geometry classifier's shared corners and multi-view depth
                // constraints protect simplification, not photographic texels.
                // Three interior samples keep mixed rock triangles at full detail.
                result[index] = IsVegetation(inset + a * .5, projection, photo!, map, vegetation, rock)
                    && IsVegetation(inset + b * .5, projection, photo!, map, vegetation, rock)
                    && IsVegetation(inset + c * .5, projection, photo!, map, vegetation, rock);
            }
        }

        return result;
    }

    private static bool IsVegetation(V3 point, CameraProjector projection, Photo photo, SemanticMap map,
        IReadOnlyList<byte> vegetation, IReadOnlyList<byte> rock)
    {
        var projected = projection.Project(point);
        if (!projected.HasValue)
        {
            return false;
        }

        var u = projected.Value.X / photo.Width;
        var v = projected.Value.Y / photo.Height;
        return SemanticProbabilities.ConservativeSample(map, vegetation, u, v) >= .75
            && SemanticProbabilities.ConservativeSample(map, rock, u, v) < .2;
    }
}
