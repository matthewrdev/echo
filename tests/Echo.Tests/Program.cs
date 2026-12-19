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

var registrations = new List<TestRegistration>();
var requireMetal = args.Contains("--require-metal", StringComparer.Ordinal);

Register(provider.GetRequiredService<MeshMeasurementTests>().Run);
Register(provider.GetRequiredService<ProjectCatalogTests>().Run, "--project-catalog");
Register(provider.GetRequiredService<ArtifactInputFilterTests>().Run, "--project-catalog");
Register(provider.GetRequiredService<CameraRegistrationTests>().Run, "--alignment-performance");
Register(provider.GetRequiredService<ProcessingAllocationTests>().Run, "--processing-allocations");
Register(provider.GetRequiredService<CloudResidencyTests>().Run, "--cloud-overlap", "--processing-allocations");
Register(provider.GetRequiredService<CloudOverlapTests>().Run, "--cloud-overlap");
Register(provider.GetRequiredService<EpipolarReductionTests>().Run, "--alignment-performance");
Register(provider.GetRequiredService<RadialCalibrationTests>().Run, "--alignment-performance", "--bundle-solver");
Register(provider.GetRequiredService<BundleLinearSolverTests>().Run, "--alignment-performance", "--bundle-solver");
Register(provider.GetRequiredService<MobilePagingTests>().Run, "--mobile");
Register(provider.GetRequiredService<MobileAlignmentTests>().Run, "--mobile");
Register(provider.GetRequiredService<MobileCoverageTests>().Run, "--coverage", "--mobile");
Register(provider.GetRequiredService<HandoffTests>().Run, "--handoff");
Register(provider.GetRequiredService<CommandHelpTests>().Run);
Register(provider.GetRequiredService<HumanOutputTests>().Run);
Register(provider.GetRequiredService<ImageProjectionTests>().Run, "--exchange");
Register(provider.GetRequiredService<RunScriptingTests>().Run);
Register(provider.GetRequiredService<ColourGradingTests>().Run);
Register(provider.GetRequiredService<ColourGradingPipelineTests>().Run);
Register(provider.GetRequiredService<LodProcessingTests>().Run, "--lod");
Register(provider.GetRequiredService<ReconstructionValidationTests>().Run, "--validation");
Register(provider.GetRequiredService<SurfaceDepthSupportTests>().Run, "--surface-depth-support", "--validation");
Register(provider.GetRequiredService<MatchingStorageTests>().Run, "--matching-storage");
Register(provider.GetRequiredService<ExclusionRegionTests>().Run, "--exclusions");
Register(provider.GetRequiredService<CropPipelineTests>().Run, "--exclusions");
Register(provider.GetRequiredService<ModelAssetCacheTests>().Run, "--model-cache");
Register(provider.GetRequiredService<SemanticArtifactReuseTests>().Run, "--model-cache");
Register(provider.GetRequiredService<FusionCandidateTests>().Run, "--fusion");
Register(provider.GetRequiredService<FusionIntegrationTests>().Run, "--fusion");
Register(provider.GetRequiredService<ProcessingTelemetryTests>().Run, "--telemetry");
Register(provider.GetRequiredService<PerformanceTraceTests>().Run, "--telemetry");
Register(provider.GetRequiredService<PerformanceDiagnosticsTests>().Run, "--telemetry");
Register(provider.GetRequiredService<PerformanceTraceExportTests>().Run, "--telemetry");
Register(provider.GetRequiredService<ProgressivePreviewTests>().Run, "--alignment-performance", "--telemetry");
Register(provider.GetRequiredService<SceneStorageTests>().Run, "--scene-storage");
Register(provider.GetRequiredService<MeshingOptimizationTests>().Run, "--mesh");
Register(provider.GetRequiredService<MeshCollisionTests>().Run, "--mesh", "--mesh-collisions");
Register(provider.GetRequiredService<DiskIoTests>().Run, "--disk-io");
Register(provider.GetRequiredService<GisExportTests>().Run, "--gis");
Register(provider.GetRequiredService<GeographicFormatTests>().Run, "--gis");
Register(provider.GetRequiredService<RunExchangeTests>().Run, "--exchange", "--gis");
Register(provider.GetRequiredService<RunExchangeTests>().RunMetadataTests, "--glb-metadata", "--exchange");
Register(provider.GetRequiredService<RunExchangeTests>().RunHandoffTests, "--gis");
Register(provider.GetRequiredService<GisCommandTests>().Run, "--gis");
Register(provider.GetRequiredService<RenderCommandTests>().Run, "--render");
Register(provider.GetRequiredService<StagePreviewTests>().Run, "--render");
Register(provider.GetRequiredService<PagingTests>().Run, "--mesh", "--paging");
Register(provider.GetRequiredService<PagingSerializationTests>().Run, "--paging");
Register(provider.GetRequiredService<MetadataTests>().Run);
Register(provider.GetRequiredService<HeifImportTests>().Run, "--handoff");
Register(provider.GetRequiredService<JsonDecodingTests>().Run);
Register(provider.GetRequiredService<TextureRunOptionsTests>().Run, "--texture");
Register(provider.GetRequiredService<MobilePhotoSubsetTests>().Run, "--photo-trimming", "--mobile");
Register(provider.GetRequiredService<PhotoDeduplicationTests>().Run, "--photo-trimming");
Register(provider.GetRequiredService<ScaleSpaceFeatureTests>().Run);
Register(provider.GetRequiredService<GuidedMatchingTests>().Run);
Register(provider.GetRequiredService<AlignmentVerificationTests>().Run, "--alignment-verification");
Register(provider.GetRequiredService<FundamentalMatrixEstimatorTests>().Run, "--alignment-verification");
Register(provider.GetRequiredService<Matrix3InverterTests>().Run);
Register(provider.GetRequiredService<RunRecoveryTests>().Run, "--mesh", "--run-recovery");
Register(provider.GetRequiredService<DepthProgressTests>().Run);
Register(provider.GetRequiredService<DepthSkyFilterTests>().Run, "--depth");
Register(provider.GetRequiredService<StereoImageFilterTests>().Run, "--depth");
Register(provider.GetRequiredService<DepthBackendTests>().Run, "--depth");
Register(provider.GetRequiredService<ProcessingMetadataTests>().Run);
Register(provider.GetRequiredService<SemanticQualityTests>().Run, "--depth");
Register(provider.GetRequiredService<VegetationCanopyTests>().Run, "--mesh", "--depth");
Register(provider.GetRequiredService<DepthRecoveryTests>().Run, "--depth");
Register(provider.GetRequiredService<DepthSamplingTests>().Run, "--depth");
Register(provider.GetRequiredService<DepthRangeTests>().Run);
Register(provider.GetRequiredService<DepthRangePreviewTests>().Run);
Register(provider.GetRequiredService<ImageSetTests>().Run, "--image-sets");
Register(provider.GetRequiredService<SubjectDistanceTests>().Run);
Register(provider.GetRequiredService<SubjectDistanceRunOptionsTests>().Run);
Register(provider.GetRequiredService<DepthNeighbourTests>().Run, "--depth");
Register(provider.GetRequiredService<StereoCostBatchTests>().Run);
Register(provider.GetRequiredService<GrayscaleSamplerTests>().Run);
Register(provider.GetRequiredService<ArtifactStorageTests>().Run);
Register(provider.GetRequiredService<ProjectManagementTests>().Run, "--project-files");
Register(provider.GetRequiredService<ProjectLayoutTests>().Run, "--project-files");
Register(provider.GetRequiredService<ConfigurationResetTests>().Run, "--project-files");
Register(provider.GetRequiredService<ProjectCloneTests>().Run, "--project-files");
Register(provider.GetRequiredService<ProjectInspectionTests>().Run);
Register(provider.GetRequiredService<GaussianBlurTests>().Run);
Register(provider.GetRequiredService<FeatureSetCacheTests>().Run, "--matching-storage");
Register(provider.GetRequiredService<ResourcePlannerTests>().Run, "--compute", "--run-recovery");
Register(provider.GetRequiredService<OrderedWorkTests>().Run);
Register(provider.GetRequiredService<ImageStageConcurrencyTests>().Run, "--matching-storage");
Register(provider.GetRequiredService<MeshQualityTests>().Run, "--mesh");
Register(provider.GetRequiredService<PhotographSelectionTests>().Run, "--mesh", "--photographs");
Register(provider.GetRequiredService<MeshPhotographRefinerTests>().Run, "--mesh", "--photograph-sharpness");
Register(provider.GetRequiredService<SurfaceCompletionTests>().Run, "--mesh", "--surface-completion");
Register(provider.GetRequiredService<FinalHoleRepairTests>().Run, "--mesh", "--surface-completion");
Register(provider.GetRequiredService<SurfaceIslandTests>().Run);
Register(provider.GetRequiredService<SkyGuardTests>().Run);
Register(provider.GetRequiredService<FusionQualityTests>().Run, "--fusion");
Register(provider.GetRequiredService<FusionSettingsTests>().Run, "--fusion");
Register(provider.GetRequiredService<TextureParameterizationTests>().Run, "--texture", "--texture-charts");
Register(suite => provider.GetRequiredService<TexturePackingTests>().Run(suite, requireMetal), "--texture");
Register(provider.GetRequiredService<TextureRestorationTests>().Run, "--photo-restoration", "--processing-allocations", "--texture");
Register(provider.GetRequiredService<TexturePriorityTests>().Run, "--texture");
Register(provider.GetRequiredService<TextureCompletionBudgetTests>().Run, "--texture", "--texture-charts");
Register(provider.GetRequiredService<TextureChartDiagnosticTests>().Run, "--texture", "--texture-charts");
Register(provider.GetRequiredService<TextureChartSeamTests>().Run, "--texture", "--texture-charts");
Register(provider.GetRequiredService<AdaptiveTextureTests>().Run, "--texture", "--texture-charts", "--adaptive-texture");
Register(provider.GetRequiredService<TextureIslandReuseTests>().Run, "--island-reuse", "--texture");
Register(provider.GetRequiredService<TexturePriorityPipelineTests>().Run, "--photo-restoration", "--texture");
Register(provider.GetRequiredService<ComputeContractTests>().Run, "--compute");
Register(suite => provider.GetRequiredService<ComputeTests>().Run(suite, requireMetal), "--compute");
Register(provider.GetRequiredService<ComputePassTests>().Run, "--compute");
Register(provider.GetRequiredService<ComputeTextureTests>().Run, "--compute");
Register(provider.GetRequiredService<TerrainRasterSourceTests>().Run, "--terrain-stitch");
Register(provider.GetRequiredService<TerrainStitchTests>().Run, "--gis", "--terrain-stitch");

Register(provider.GetRequiredService<FusionIntegrationTests>().RunMetal, "--compute", "--fusion");
Register(provider.GetRequiredService<ProcessingSettingsTests>().Run, "--reconstruction");
Register(provider.GetRequiredService<TextureTests>().Run, "--reconstruction", "--texture");
Register(provider.GetRequiredService<ProcessingEfficiencyTests>().Run, "--reconstruction");
Register(provider.GetRequiredService<LineFeatureTests>().Run, "--reconstruction");
Register(provider.GetRequiredService<ResetCommandTests>().Run, "--reconstruction");
Register(provider.GetRequiredService<FeatureExtractionTests>().Run, "--reconstruction");
Register(provider.GetRequiredService<CloudProcessingTests>().Run, "--reconstruction", "--cloud-overlap");
Register(provider.GetRequiredService<VisualReconstructionTests>().Run, "--reconstruction");
Register(provider.GetRequiredService<ReconstructionTests>().Run, "--reconstruction");

var selectedGroups = registrations.SelectMany(item => item.Groups).Intersect(args).ToHashSet(StringComparer.Ordinal);
var unknown = args.Except(selectedGroups).Except(["--benchmark", "--require-metal"]).ToArray();
if (unknown.Length > 0)
{
    Console.Error.WriteLine("Unknown test selection: " + string.Join(", ", unknown));
    return 2;
}

if (args.Contains("--benchmark") && !selectedGroups.Contains("--compute"))
{
    Console.Error.WriteLine("--benchmark requires --compute.");
    return 2;
}

var tests = new TestSuite();
System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
foreach (var registration in registrations)
{
    if (selectedGroups.Count == 0 || registration.Groups.Any(selectedGroups.Contains))
    {
        registration.Run(tests);
    }
}

if (selectedGroups.Contains("--compute") && args.Contains("--benchmark", StringComparer.Ordinal))
{
    provider.GetRequiredService<ComputeBenchmarks>().Run();
}

return tests.Finish();

void Register(Action<TestSuite> run, params string[] groups)
{
    registrations.Add(new TestRegistration(run, groups));
}
