using Echo.Resources;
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
using Echo.Migrate;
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
using Echo.Tests;
using Echo.Texturing;
using Echo.Texturing.Metal;
using Echo.Validation;
using Microsoft.Extensions.DependencyInjection;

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
    .AddCli<Echo.Handoff.HandoffProcessing>()
    .AddMigrate()
    .AddValidation()
    .AddTests();

using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

var referenceAssetsIndex = Array.IndexOf(args, "--reference-assets");
if (args.Length == 2 && args[0] == "--mobile-alignment-fixture")
{
    provider.GetRequiredService<MobileAlignmentFixture>().Create(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--mobile-review-fixture")
{
    provider.GetRequiredService<MobileReviewFixture>().Create(args[1]);
    return 0;
}

if (referenceAssetsIndex >= 0)
{
    var assetsRoot = referenceAssetsIndex + 1 < args.Length ? args[referenceAssetsIndex + 1] : Environment.GetEnvironmentVariable("ECHO_REFERENCE_ASSETS_ROOT");
    if (string.IsNullOrWhiteSpace(assetsRoot))
    {
        Console.Error.WriteLine("Pass --reference-assets PATH or set ECHO_REFERENCE_ASSETS_ROOT to the downloaded 3d-assets directory.");
        return 2;
    }

    var referenceTests = new TestSuite();
    provider.GetRequiredService<ReferenceDatasetTests>().Run(referenceTests, assetsRoot);
    return referenceTests.Finish();
}

if (args.Contains("--cloud-overlap-benchmark", StringComparer.Ordinal))
{
    provider.GetRequiredService<CloudOverlapTests>().Benchmark();
    return 0;
}

if (args.Contains("--lod-parallel-benchmark", StringComparer.Ordinal))
{
    provider.GetRequiredService<LodProcessingTests>().BenchmarkParallel(args.Contains("--terrain", StringComparer.Ordinal));
    return 0;
}

if (args.Contains("--lod-benchmark", StringComparer.Ordinal))
{
    provider.GetRequiredService<LodProcessingTests>().Benchmark();
    return 0;
}

string[] groupOptions =
[
    "--adaptive-texture",
    "--alignment-performance",
    "--alignment-verification",
    "--bundle-solver",
    "--cloud-overlap",
    "--compute",
    "--depth",
    "--disk-io",
    "--exchange",
    "--glb-metadata",
    "--exclusions",
    "--fusion",
    "--gis",
    "--handoff",
    "--image-sets",
    "--island-reuse",
    "--lod",
    "--matching-storage",
    "--mesh",
    "--mesh-collisions",
    "--mobile",
    "--coverage",
    "--model-cache",
    "--paging",
    "--photo-restoration",
    "--photo-trimming",
    "--photograph-sharpness",
    "--photographs",
    "--processing-allocations",
    "--project-catalog",
    "--project-files",
    "--reconstruction",
    "--run-recovery",
    "--scene-storage",
    "--surface-completion",
    "--surface-depth-support",
    "--telemetry",
    "--terrain-stitch",
    "--texture",
    "--render",
    "--texture-charts",
    "--validation",
];
var selectedGroups = args.Where(argument => groupOptions.Contains(argument, StringComparer.Ordinal)).ToHashSet(StringComparer.Ordinal);
var runAll = selectedGroups.Count == 0;
var requireMetal = args.Contains("--require-metal", StringComparer.Ordinal);
var tests = new TestSuite();

Run(provider.GetRequiredService<MeshMeasurementTests>().Run);
Run(provider.GetRequiredService<ProjectCatalogTests>().Run, "--project-catalog");
Run(provider.GetRequiredService<ArtifactInputFilterTests>().Run, "--project-catalog");
Run(provider.GetRequiredService<CameraRegistrationTests>().Run, "--alignment-performance");
Run(provider.GetRequiredService<ProcessingAllocationTests>().Run, "--processing-allocations");
Run(provider.GetRequiredService<CloudResidencyTests>().Run, "--cloud-overlap", "--processing-allocations");
Run(provider.GetRequiredService<CloudOverlapTests>().Run, "--cloud-overlap");
Run(provider.GetRequiredService<EpipolarReductionTests>().Run, "--alignment-performance");
Run(provider.GetRequiredService<RadialCalibrationTests>().Run, "--alignment-performance", "--bundle-solver");
Run(provider.GetRequiredService<BundleLinearSolverTests>().Run, "--alignment-performance", "--bundle-solver");
Run(provider.GetRequiredService<MobilePagingTests>().Run, "--mobile");
Run(provider.GetRequiredService<MobileAlignmentTests>().Run, "--mobile");
Run(provider.GetRequiredService<MobileCoverageTests>().Run, "--coverage", "--mobile");
Run(provider.GetRequiredService<HandoffTests>().Run, "--handoff");
Run(provider.GetRequiredService<CommandHelpTests>().Run);
Run(provider.GetRequiredService<HumanOutputTests>().Run);
Run(provider.GetRequiredService<ImageProjectionTests>().Run, "--exchange");
Run(provider.GetRequiredService<RunScriptingTests>().Run);
Run(provider.GetRequiredService<ColourGradingTests>().Run);
Run(provider.GetRequiredService<ColourGradingPipelineTests>().Run);
Run(provider.GetRequiredService<LodProcessingTests>().Run, "--lod");
Run(provider.GetRequiredService<ReconstructionValidationTests>().Run, "--validation");
Run(provider.GetRequiredService<SurfaceDepthSupportTests>().Run, "--surface-depth-support", "--validation");
Run(provider.GetRequiredService<MatchingStorageTests>().Run, "--matching-storage");
Run(provider.GetRequiredService<MatchingMigrationTests>().Run, "--matching-storage");
Run(provider.GetRequiredService<ExclusionRegionTests>().Run, "--exclusions");
Run(provider.GetRequiredService<CropPipelineTests>().Run, "--exclusions");
Run(provider.GetRequiredService<ModelAssetCacheTests>().Run, "--model-cache");
Run(provider.GetRequiredService<SemanticArtifactReuseTests>().Run, "--model-cache");
Run(provider.GetRequiredService<FusionCandidateTests>().Run, "--fusion");
Run(provider.GetRequiredService<FusionIntegrationTests>().Run, "--fusion");
Run(provider.GetRequiredService<ProcessingTelemetryTests>().Run, "--telemetry");
Run(provider.GetRequiredService<PerformanceTraceTests>().Run, "--telemetry");
Run(provider.GetRequiredService<PerformanceDiagnosticsTests>().Run, "--telemetry");
Run(provider.GetRequiredService<PerformanceTraceExportTests>().Run, "--telemetry");
Run(provider.GetRequiredService<ProgressivePreviewTests>().Run, "--alignment-performance", "--telemetry");
Run(provider.GetRequiredService<SceneStorageTests>().Run, "--scene-storage");
Run(provider.GetRequiredService<MeshingOptimizationTests>().Run, "--mesh");
Run(provider.GetRequiredService<MeshCollisionTests>().Run, "--mesh", "--mesh-collisions");
Run(provider.GetRequiredService<DiskIoTests>().Run, "--disk-io");
Run(provider.GetRequiredService<GisExportTests>().Run, "--gis");
Run(provider.GetRequiredService<GeographicFormatTests>().Run, "--gis");
Run(provider.GetRequiredService<RunExchangeTests>().Run, "--exchange", "--gis");
Run(provider.GetRequiredService<RunExchangeTests>().RunMetadataTests, "--glb-metadata", "--exchange");
Run(provider.GetRequiredService<RunExchangeTests>().RunHandoffTests, "--gis");
Run(provider.GetRequiredService<GisCommandTests>().Run, "--gis");
Run(provider.GetRequiredService<RenderCommandTests>().Run, "--render");
Run(provider.GetRequiredService<StagePreviewTests>().Run, "--render");
Run(provider.GetRequiredService<PagingTests>().Run, "--mesh", "--paging");
Run(provider.GetRequiredService<PagingSerializationTests>().Run, "--paging");
Run(provider.GetRequiredService<MetadataTests>().Run);
Run(provider.GetRequiredService<HeifImportTests>().Run, "--handoff");
Run(provider.GetRequiredService<JsonDecodingTests>().Run);
Run(provider.GetRequiredService<TextureRunOptionsTests>().Run, "--texture");
Run(provider.GetRequiredService<MobilePhotoSubsetTests>().Run, "--photo-trimming");
Run(provider.GetRequiredService<PhotoDeduplicationTests>().Run, "--photo-trimming");
Run(provider.GetRequiredService<ScaleSpaceFeatureTests>().Run);
Run(provider.GetRequiredService<GuidedMatchingTests>().Run);
Run(provider.GetRequiredService<AlignmentVerificationTests>().Run, "--alignment-verification");
Run(provider.GetRequiredService<FundamentalMatrixEstimatorTests>().Run, "--alignment-verification");
Run(provider.GetRequiredService<Matrix3InverterTests>().Run);
Run(provider.GetRequiredService<RunRecoveryTests>().Run, "--mesh", "--run-recovery");
Run(provider.GetRequiredService<DepthProgressTests>().Run);
Run(provider.GetRequiredService<DepthSkyFilterTests>().Run, "--depth");
Run(provider.GetRequiredService<StereoImageFilterTests>().Run, "--depth");
Run(provider.GetRequiredService<DepthBackendTests>().Run, "--depth");
Run(provider.GetRequiredService<ProcessingMetadataTests>().Run);
Run(provider.GetRequiredService<SemanticQualityTests>().Run, "--depth");
Run(provider.GetRequiredService<VegetationCanopyTests>().Run, "--mesh", "--depth");
Run(provider.GetRequiredService<DepthRecoveryTests>().Run, "--depth");
Run(provider.GetRequiredService<DepthSamplingTests>().Run, "--depth");
Run(provider.GetRequiredService<DepthRangeTests>().Run);
Run(provider.GetRequiredService<DepthRangePreviewTests>().Run);
Run(provider.GetRequiredService<ImageSetTests>().Run, "--image-sets");
Run(provider.GetRequiredService<SubjectDistanceTests>().Run);
Run(provider.GetRequiredService<SubjectDistanceRunOptionsTests>().Run);
Run(provider.GetRequiredService<DepthNeighbourTests>().Run, "--depth");
Run(provider.GetRequiredService<StereoCostBatchTests>().Run);
Run(provider.GetRequiredService<GrayscaleSamplerTests>().Run);
Run(provider.GetRequiredService<ArtifactStorageTests>().Run);
Run(provider.GetRequiredService<ProjectManagementTests>().Run, "--project-files");
Run(provider.GetRequiredService<ProjectLayoutTests>().Run, "--project-files");
Run(provider.GetRequiredService<ConfigurationResetTests>().Run, "--project-files");
Run(provider.GetRequiredService<ProjectCloneTests>().Run, "--project-files");
Run(provider.GetRequiredService<ProjectInspectionTests>().Run);
Run(provider.GetRequiredService<GaussianBlurTests>().Run);
Run(provider.GetRequiredService<FeatureSetCacheTests>().Run, "--matching-storage");
Run(provider.GetRequiredService<ResourcePlannerTests>().Run, "--compute", "--run-recovery");
Run(provider.GetRequiredService<OrderedWorkTests>().Run);
Run(provider.GetRequiredService<ImageStageConcurrencyTests>().Run, "--matching-storage");
Run(provider.GetRequiredService<MeshQualityTests>().Run, "--mesh");
Run(provider.GetRequiredService<PhotographSelectionTests>().Run, "--mesh", "--photographs");
Run(provider.GetRequiredService<MeshPhotographRefinerTests>().Run, "--mesh", "--photograph-sharpness");
Run(provider.GetRequiredService<SurfaceCompletionTests>().Run, "--mesh", "--surface-completion");
Run(provider.GetRequiredService<FinalHoleRepairTests>().Run, "--mesh", "--surface-completion");
Run(provider.GetRequiredService<SurfaceIslandTests>().Run);
Run(provider.GetRequiredService<SkyGuardTests>().Run);
Run(provider.GetRequiredService<FusionQualityTests>().Run, "--fusion");
Run(provider.GetRequiredService<FusionSettingsTests>().Run, "--fusion");
Run(provider.GetRequiredService<TextureParameterizationTests>().Run, "--texture", "--texture-charts");
Run(suite => provider.GetRequiredService<TexturePackingTests>().Run(suite, requireMetal), "--texture");
Run(provider.GetRequiredService<TextureRestorationTests>().Run, "--photo-restoration", "--processing-allocations", "--texture");
Run(provider.GetRequiredService<TexturePriorityTests>().Run, "--texture");
Run(provider.GetRequiredService<TextureCompletionBudgetTests>().Run, "--texture", "--texture-charts");
Run(provider.GetRequiredService<TextureChartDiagnosticTests>().Run, "--texture", "--texture-charts");
Run(provider.GetRequiredService<TextureChartSeamTests>().Run, "--texture", "--texture-charts");
Run(provider.GetRequiredService<AdaptiveTextureTests>().Run, "--texture", "--texture-charts", "--adaptive-texture");
Run(provider.GetRequiredService<TextureIslandReuseTests>().Run, "--island-reuse", "--texture");
Run(provider.GetRequiredService<TexturePriorityPipelineTests>().Run, "--photo-restoration", "--texture");
Run(provider.GetRequiredService<ComputeContractTests>().Run, "--compute");
Run(suite => provider.GetRequiredService<ComputeTests>().Run(suite, requireMetal), "--compute");
Run(provider.GetRequiredService<ComputePassTests>().Run, "--compute");
Run(provider.GetRequiredService<ComputeTextureTests>().Run, "--compute");
Run(provider.GetRequiredService<TerrainRasterSourceTests>().Run, "--terrain-stitch");
Run(provider.GetRequiredService<TerrainStitchTests>().Run, "--gis", "--terrain-stitch");

// These suites are also run by the reconstruction group in the default run.
if (!runAll && !selectedGroups.Contains("--reconstruction"))
{
    Run(provider.GetRequiredService<CloudProcessingTests>().Run, "--cloud-overlap");
    Run(provider.GetRequiredService<TextureTests>().Run, "--texture");
}

if (selectedGroups.Contains("--compute"))
{
    provider.GetRequiredService<FusionIntegrationTests>().RunMetal(tests);
    if (args.Contains("--benchmark", StringComparer.Ordinal))
    {
        provider.GetRequiredService<ComputeBenchmarks>().Run();
    }
}

var result = tests.Finish();
if (runAll || selectedGroups.Contains("--reconstruction"))
{
    result = Math.Max(result, provider.GetRequiredService<ReconstructionTests>().Run());
}

return result;

void Run(Action<TestSuite> run, params string[] groups)
{
    if (runAll || groups.Any(selectedGroups.Contains))
    {
        run(tests);
    }
}
