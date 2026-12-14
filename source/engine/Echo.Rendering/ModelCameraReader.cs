using System.Text.Json;
using Echo.Models;

namespace Echo.Rendering;

public sealed class ModelCameraReader : IModelCameraReader
{
    public ModelCamera Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var camera = JsonSerializer.Deserialize(stream, RenderJsonContext.Default.ModelCamera)
                ?? throw new EchoException("Empty camera file.", 2);
            if (string.IsNullOrWhiteSpace(camera.ImageId))
            {
                camera = camera with
                {
                    ImageId = "custom"
                };
            }

            camera.Validate();
            return camera;
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new EchoException($"Cannot read --camera-file: {error.Message}", 2);
        }
    }
}
