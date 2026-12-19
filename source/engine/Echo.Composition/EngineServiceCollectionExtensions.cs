using Echo.Resources;
using Echo.Compute;
using Echo.Compute.Metal;
using Echo.DenseCloud;
using Echo.Depth;
using Echo.Depth.Metal;
using Echo.Export;
using Echo.Features;
using Echo.Fusion;
using Echo.Imaging;
using Echo.Infrastructure;
using Echo.Lines;
using Echo.Matching;
using Echo.Meshing;
using Echo.Metadata;
using Echo.Optimization.Accelerate;
using Echo.Pipeline;
using Echo.Projects;
using Echo.Reconstruction;
using Echo.SceneSemantics;
using Echo.Simplification;
using Echo.Storage;
using Echo.SurfaceCompletion;
using Echo.Telemetry;
using Echo.Texturing;
using Echo.Texturing.Metal;
using Microsoft.Extensions.DependencyInjection;

namespace Echo.Composition;

public static class EngineServiceCollectionExtensions
{
    public static IServiceCollection AddEchoEngine(this IServiceCollection services)
    {
        Echo.Logging.LoggingServiceCollectionExtensions.AddLogging(services);
        return services
            .AddCompute()
            .AddMetalCompute()
            .AddDenseCloud()
            .AddDepth()
            .AddMetalDepth()
            .AddExport()
            .AddFeatures()
            .AddFusion()
            .AddImaging()
            .AddInfrastructure()
            .AddLines()
            .AddMatching()
            .AddMeshing()
            .AddMetadata()
            .AddAccelerateOptimization()
            .AddPipeline()
            .AddProjects()
            .AddReconstruction()
            .AddSceneSemantics()
            .AddSimplification()
            .AddResources()
            .AddStorage()
            .AddSurfaceCompletion()
            .AddTelemetry()
            .AddTexturing()
            .AddMetalTexturing();
    }
}
