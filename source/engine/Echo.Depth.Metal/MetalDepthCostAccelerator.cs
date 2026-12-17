using System.Buffers;
using System.Text;
using Echo.Compute;
using Echo.Telemetry;
using System.Security.Cryptography;

namespace Echo.Depth.Metal;

/// <summary>Prepares an optional Metal stereo-cost session; the CPU estimator owns depth selection and acceptance.</summary>
public sealed class MetalDepthCostAccelerator : IDepthCostAccelerator, IDisposable
{
    private readonly IPerformanceTrace trace;
    private readonly Lazy<MetalDepthPipelineHandle> pipeline;

    public MetalDepthCostAccelerator(IPerformanceTrace trace)
    {
        this.trace = trace;
        pipeline = new Lazy<MetalDepthPipelineHandle>(Compile);
    }

    public string Backend => "metal";

    public IDepthCostSession Open(StereoView[] views, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            throw new DepthAccelerationException("Metal requires macOS or iOS.");
        }

        try
        {
            var program = pipeline.Value;
            var packedViews = new float[checked(views.Length * 24)];
            // Remove large world-coordinate offsets before reducing precision.
            // Stereo geometry depends on relative positions, not the world origin.
            var origin = views[0].Centre;
            var grayCount = views.Sum(view => checked(view.Width * view.Height));
            var gray = ArrayPool<float>.Shared.Rent(grayCount);
            try
            {
                var offset = 0;
                for (var index = 0; index < views.Length; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var view = views[index];
                    var packed = packedViews.AsSpan(index * 24, 24);
                    packed[0] = (float)(view.Centre.X - origin.X);
                    packed[1] = (float)(view.Centre.Y - origin.Y);
                    packed[2] = (float)(view.Centre.Z - origin.Z);
                    for (var element = 0; element < 9; element++)
                    {
                        packed[3 + element] = (float)view.WorldToCamera[element];
                    }

                    packed[12] = (float)view.PatchRight.X;
                    packed[13] = (float)view.PatchRight.Y;
                    packed[14] = (float)view.PatchRight.Z;
                    packed[15] = (float)view.PatchDown.X;
                    packed[16] = (float)view.PatchDown.Y;
                    packed[17] = (float)view.PatchDown.Z;
                    packed[18] = (float)view.Focal;
                    packed[19] = view.Width;
                    packed[20] = view.Height;
                    packed[21] = BitConverter.Int32BitsToSingle(offset);
                    var count = checked(view.Width * view.Height);
                    view.Gray.AsSpan(0, count).CopyTo(gray.AsSpan(offset));
                    offset += count;
                }

                var details = new StringBuilder(2048);
                var pointer = MetalDepthNative.Create(program, packedViews, views.Length, gray, grayCount, details, details.Capacity);
                if (pointer == IntPtr.Zero)
                {
                    throw new DepthAccelerationException(details.ToString());
                }

                return new MetalDepthCostSession(new MetalDepthHandle(pointer), details.ToString(), program.Fingerprint, origin, trace);
            }
            finally
            {
                ArrayPool<float>.Shared.Return(gray);
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or IOException)
        {
            throw new DepthAccelerationException("Metal module unavailable: " + error.Message);
        }
    }

    private MetalDepthPipelineHandle Compile()
    {
        using var stream = typeof(MetalDepthCostAccelerator).Assembly.GetManifestResourceStream("Echo.Depth.Metal.Native.StereoCost.metal")
            ?? throw new IOException("The embedded stereo Metal shader is missing.");
        using var reader = new StreamReader(stream);
        var source = MetalShaderSource.WithoutDocumentation(reader.ReadToEnd());
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        // The summary pass changes only the readback representation. The
        // arithmetic shader above remains the reconstruction fingerprint.
        using var summary = typeof(MetalDepthCostAccelerator).Assembly.GetManifestResourceStream("Echo.Depth.Metal.Native.StereoSummary.metal")
            ?? throw new IOException("The embedded stereo summary shader is missing.");
        using var summaryReader = new StreamReader(summary);
        source += "\n" + summaryReader.ReadToEnd();
        var details = new StringBuilder(2048);
        var pointer = MetalDepthNative.Compile(source, details, details.Capacity);
        if (pointer == IntPtr.Zero)
        {
            throw new DepthAccelerationException(details.ToString());
        }

        return new MetalDepthPipelineHandle(pointer, fingerprint);
    }

    public void Dispose()
    {
        if (pipeline.IsValueCreated)
        {
            pipeline.Value.Dispose();
        }
    }
}
