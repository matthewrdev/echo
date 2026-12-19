using Echo.Cli;
using Echo.Composition;
using Echo.ImageProjection;
using Echo.Rendering;
using Echo.Tests;
using Echo.Validation;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services
    .AddEchoEngine()
    .AddImageProjection()
    .AddRendering()
    .AddCli()
    .AddValidation()
    .AddTests(args.Contains("--require-metal", StringComparer.Ordinal));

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

var registrations = provider.GetServices<TestRegistration>().ToArray();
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
