using Echo.Resources;
using System.Globalization;
using Echo.Cli;
using Echo.Compute;
using Echo.Compute.Metal;
using Echo.DenseCloud;
using Echo.Depth;
using Echo.Depth.Metal;
using Echo.Export;
using Echo.Features;
using Echo.Fusion;
using Echo.Imaging;
using Echo.ImageProjection;
using Echo.Infrastructure;
using Echo.Lines;
using Echo.Matching;
using Echo.Meshing;
using Echo.Metadata;
using Echo.Optimization;
using Echo.Optimization.Accelerate;
using Echo.Pipeline;
using Echo.Projects;
using Echo.Reconstruction;
using Echo.Rendering;
using Echo.SceneSemantics;
using Echo.Simplification;
using Echo.Storage;
using Echo.SurfaceCompletion;
using Echo.Telemetry;
using Echo.Texturing;
using Echo.Texturing.Metal;
using Microsoft.Extensions.DependencyInjection;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
var services = new ServiceCollection();
Echo.Logging.LoggingServiceCollectionExtensions.AddLogging(services);
services
    .AddCompute()
    .AddMetalCompute()
    .AddDenseCloud()
    .AddDepth()
    .AddMetalDepth()
    .AddExport()
    .AddFeatures()
    .AddFusion()
    .AddImaging()
    .AddImageProjection()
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
    .AddMetalTexturing()
    .AddRendering()
    .AddCli<Echo.Handoff.HostedHandoffProcessing>();

var worker = Environment.GetEnvironmentVariable("ECHO_WORKER_ID");
Environment.SetEnvironmentVariable("ECHO_WORKER_ID", null);
if (OperatingSystem.IsMacOS() && worker == null)
{
    services.AddSingleton<Echo.Cli.Commands.Processing.HostedRun>();
}

using var provider = services.BuildServiceProvider();

var exitCode = provider.GetRequiredService<ICommandApplication>().Run(args);
if (Guid.TryParseExact(worker, "D", out _))
{
    var result = provider.GetRequiredService<Echo.Host.IHostStore>().PathFor(worker + ".result");
    File.WriteAllText(result, exitCode.ToString(CultureInfo.InvariantCulture));
}

return exitCode;
