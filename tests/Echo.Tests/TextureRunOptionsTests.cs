using Echo.Cli.Commands.Processing;
using Echo.Cli;
using Echo.Models;
using Echo.Projects;
using Echo.Texturing.Layout;

namespace Echo.Tests;

public sealed class TextureRunOptionsTests
{
    private readonly RunOptionsFixture fixture;
    private readonly IArgumentParser parser;
    private readonly IProjectStoreFactory stores;

    public TextureRunOptionsTests(RunOptionsFixture fixture, IArgumentParser parser,
        IProjectStoreFactory stores)
    {
        this.fixture = fixture;
        this.parser = parser;
        this.stores = stores;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Texture CLI options accept strengths and reject invalid or ambiguous values", () =>
        {
            var defaults = new Settings();
            Check(defaults.TextureColourEnhancement == .5 && defaults.TextureSeamBlendPixels == 4, "Both finishing operations default on");
            var enabled = TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--colour-tuning", "on", "--edge-softening", "on"]))!;
            Check(enabled.ColourStrength == .5 && enabled.SeamWidth == 4, "On selects the documented defaults");
            var tuned = TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--colour-tuning", ".7", "--edge-softening", "8"]))!;
            Check(tuned.ColourStrength == .7 && tuned.SeamWidth == 8, "Numeric strengths are retained");
            foreach (var value in new[] { "NaN", "Infinity", "-0.1", "1.1", "yes" })
            {
                Expect<EchoException>(() => TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--colour-tuning", value])));
            }

            foreach (var value in new[] { "-1", "17", "2.5", "yes" })
            {
                Expect<EchoException>(() => TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--edge-softening", value])));
            }

            Expect<EchoException>(() => parser.Parse(["run", "start", "--colour-tuning"]));
            Expect<EchoException>(() => parser.Parse(["run", "start", "--edge-softening", "on", "--edge-softening", "off"]));
        });
        tests.Run("Packing ratios control resolution and survive project snapshots", PackingResolution);
        tests.Run("CLI finishing overrides are frozen per run without editing the project or changing feature checkpoints", RunSnapshot);
    }

    private void PackingResolution()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-packing-resolution-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(directory);
        store.Init("Packing resolution");
        try
        {
            Check(store.Load().Settings.TexturePackingDivisor == 0, "Balanced projects use automatic packing");
            foreach (var divisor in new[] { 0, 1, 2, 4 })
            {
                var value = divisor == 0 ? "auto" : $"1:{divisor}";
                var options = TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--packing-ratio", value]))!;
                store.Edit(project => options.Apply(project.Settings));
                var saved = store.Load().Settings;
                Check(saved.TexturePackingDivisor == divisor, "Packing ratio survives the binary snapshot");
                var plan = new TextureResolutionPlan(8192, 4, saved.TexturePackingDivisor);
                var expectedSize = divisor == 1 ? 8192 : divisor == 2 ? 4096 : 2048;
                Check(plan.MinimumSize == expectedSize && plan.Gutter == 4, "8K packing uses the selected grid and retains its gutter");
                Check(plan.Scale * plan.MinimumSize == 8192, "Packing never changes the output atlas size");
                Check(new TextureResolutionPlan(1024, 4, divisor).MinimumSize == (divisor == 0 ? 1024 : 1024 / divisor),
                    "Explicit ratios also apply to small LOD atlases");
            }

            foreach (var value in new[] { "1:3", "2:1", "0", "NaN", "half" })
            {
                Expect<EchoException>(() => TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--packing-ratio", value])));
            }

            var invalid = new Settings { TexturePackingDivisor = 3 };
            Expect<EchoException>(invalid.Validate);
            Expect<ArgumentOutOfRangeException>(() => new TextureResolutionPlan(8192, 4, 3));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private void RunSnapshot()
    {
        fixture.Verify(["--colour-tuning", "off", "--edge-softening", "off"], ["--colour-tuning", "on"], (disabled, enabled) =>
        {
            Check(disabled.FusionIslandMode == IslandTrimMode.Off && disabled.MeshIslandMode == IslandTrimMode.Small,
                "New runs preserve the project cleanup choices");
            Check(disabled.TextureColourEnhancement == 0 && disabled.TextureSeamBlendPixels == 0,
                "The saved run records both overrides");
            Check(enabled.TextureColourEnhancement == .5 && enabled.TextureSeamBlendPixels == 4,
                "Finishing defaults stay enabled after an off override");
        }, settings =>
        {
            settings.FusionIslandMode = IslandTrimMode.Off;
            settings.MeshIslandMode = IslandTrimMode.Small;
        });
    }
}
