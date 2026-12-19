namespace Echo.ImageProjection;

public sealed record PointObservation(string ImageId, string Name, double[] Pixel, double Distance, double? SurfaceDistance);
