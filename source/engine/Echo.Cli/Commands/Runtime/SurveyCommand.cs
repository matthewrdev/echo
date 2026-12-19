using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Echo.Rendering;

namespace Echo.Cli.Commands.Runtime;

public sealed class SurveyCommand : ICliCommand
{
    private readonly INativeToolProcess renderer;

    public SurveyCommand(INativeToolProcess renderer)
    {
        this.renderer = renderer;
    }

    public IReadOnlyCollection<string> Names => ["survey"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("survey splat", "survey splat MODEL.splat --output FILE.png [--view VIEW]", "Render a Gaussian splat cloud."),
        new("survey section", "survey section MODEL.glb --level VALUE [--angle DEGREES] --output FILE.csv", "Export horizontal or vertical section segments."),
        new("survey contours", "survey contours MODEL.glb --level VALUE --interval VALUE --output FILE.csv", "Export contour segments in model coordinates."),
        new("survey inclination", "survey inclination MODEL.glb --output FILE.png [--view VIEW]", "Render surface inclination."),
        new("survey orthographic", "survey orthographic MODEL.glb --output FILE.png [--view VIEW]", "Render an orthographic image."),
        new("survey sun", "survey sun MODEL.glb --lat LAT --lon LON --date ISO8601 --output FILE.png [--view VIEW]", "Estimate sunlight and occlusion."),
        new("survey change", "survey change MODEL.glb --reference OTHER.glb --tolerance VALUE --output FILE.png [--view VIEW]", "Compare co-registered models.")
    ];

    public int Execute(Arguments arguments)
    {
        var mode = arguments.RequiredWord(1);
        var usage = Usage.SingleOrDefault(entry => entry.Path == "survey " + mode);
        if (usage == null || arguments.Words.Count != 3)
        {
            throw new ArgumentException("Use echo survey --help.");
        }

        var destination = Path.GetFullPath(arguments.Get("output", null) ?? throw new ArgumentException("Missing --output."));
        if (File.Exists(destination))
        {
            throw new IOException("Choose a new output file.");
        }

        var request = new Dictionary<string, object>
        {
            ["input"] = Path.GetFullPath(arguments.RequiredWord(2)),
            ["output"] = destination,
            ["mode"] = mode
        };
        foreach (var option in arguments.Options.Keys.Where(key => key != "output"))
        {
            if (!usage.Syntax.Contains("--" + option + " ", StringComparison.Ordinal))
            {
                throw new ArgumentException("Unexpected option. Use " + usage.Syntax);
            }

            var name = option switch
            {
                "lat" => "latitude",
                "lon" => "longitude",
                _ => option
            };
            request[name] = option switch
            {
                "reference" => Path.GetFullPath(arguments.Options[option]!),
                "view" or "date" => arguments.Options[option]!,
                _ => arguments.Number(option)
            };
        }

        var type = (JsonTypeInfo<JsonElement>)JsonSerializerOptions.Default.GetTypeInfo(typeof(JsonElement));
        var result = renderer.Invoke("survey", JsonSerializer.SerializeToElement(request), type, type);
        Console.WriteLine(result.GetRawText());
        return 0;
    }
}
