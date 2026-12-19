using Echo.Cli.Commands.Processing;
using Echo.Cli;
using Echo.Infrastructure;
using Echo.Models;

namespace Echo.Tests;

public sealed class SubjectDistanceRunOptionsTests
{
    private readonly RunOptionsFixture fixture;
    private readonly IArgumentParser parser;
    private readonly IJsonCodec json;

    public SubjectDistanceRunOptionsTests(RunOptionsFixture fixture, IArgumentParser parser,
        IJsonCodec json)
    {
        this.fixture = fixture;
        this.parser = parser;
        this.json = json;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Subject distance CLI and settings validate automatic, off and finite positive custom limits", () =>
        {
            Check(new Settings().SubjectDistanceMode == SubjectDistanceMode.Auto, "Subject limiting defaults to automatic");
            Check(Parse("auto").Mode == SubjectDistanceMode.Auto && Parse("OFF").Mode == SubjectDistanceMode.Off, "Named controls parse without case sensitivity");
            var manual = Parse("125.5");
            Check(manual.Mode == SubjectDistanceMode.Manual && manual.MaximumDistance == 125.5, "A numeric value selects a custom cap");
            foreach (var value in new[] { "NaN", "Infinity", "0", "-1", "yes" })
            {
                Expect<EchoException>(() => Parse(value));
            }

            Expect<EchoException>(() => parser.Parse(["run", "start", "--subject-distance"]));
            Expect<EchoException>(() => parser.Parse(["run", "start", "--subject-distance", "off", "--subject-distance", "auto"]));
            var settings = new Settings();
            manual.Apply(settings);
            var copy = json.Clone(settings);
            Check(copy.SubjectDistanceMode == SubjectDistanceMode.Manual && copy.SubjectDistanceLimit == 125.5, "The setting survives project serialization");
            Check(json.Encode(settings).Contains("\"subjectDistanceMode\": \"manual\""), "Wire mode names are consistent with the native app");
            copy.SubjectDistanceLimit = double.NaN;
            Expect<EchoException>(copy.Validate);
        });
        tests.Run("Subject distance run overrides preserve the project, upstream checkpoints and frozen resume settings", RunSnapshot);
    }

    private SubjectDistanceRunOptions Parse(string value)
    {
        return SubjectDistanceRunOptionParser.Parse(parser.Parse(["run", "start", "--subject-distance", value]))!;
    }

    private void RunSnapshot()
    {
        fixture.Verify(["--subject-distance", "125"], ["--subject-distance", "off"], (limited, automatic) =>
        {
            Check(limited.SubjectDistanceMode == SubjectDistanceMode.Manual && limited.SubjectDistanceLimit == 125,
                "The run snapshot records the override");
            Check(automatic.SubjectDistanceMode == SubjectDistanceMode.Auto, "The custom override does not persist into later runs");
        });
    }
}
