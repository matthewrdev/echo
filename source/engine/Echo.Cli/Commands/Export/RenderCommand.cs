using System.Globalization;
using Echo.Models;
using Echo.Projects;
using Echo.Rendering;

namespace Echo.Cli.Commands.Export;

public sealed class RenderCommand : ICliCommand
{
    private readonly IProjectStoreFactory stores;
    private readonly IModelRenderer renderer;
    private readonly IModelCameraReader cameraReader;
    private readonly ICommandOutput output;

    public RenderCommand(IProjectStoreFactory stores, IModelRenderer renderer, ICommandOutput output, IModelCameraReader cameraReader)
    {
        this.stores = stores;
        this.renderer = renderer;
        this.output = output;
        this.cameraReader = cameraReader;
    }

    public IReadOnlyCollection<string> Names => ["render"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("render",
            "render FILE.glb --output NEW_FILE.png\n  echo --project PATH render --output NEW_FILE.png [--run RUN_ID]\n    [--width 1600 --height 1000] [--view front|back|left|right|top|oblique | --camera-file POSE.json]\n    [--mode textured|solid|wireframe|normals|density] [--density-scale absolute|auto] [--density-unit m|cm|cm2|unit]",
            "Render an Echo-exported GLB to a new PNG using macOS and Metal. The project default is the latest run.\nCamera JSON uses centre [x,y,z], column-major world-to-camera rotation [9] (right, down, forward axes), focalPixels, photoWidth, photoHeight and optional imageId. Density statistics cover the full model.\nMaximum size is 8192 per side and 16,777,216 pixels total."),
    ];

    public int Execute(Arguments arguments)
    {
        var supported = new HashSet<string> { "project", "run", "output", "width", "height", "view", "mode", "json", "camera-file", "density-scale", "density-unit" };
        if (arguments.Options.Keys.Any(key => !supported.Contains(key)))
        {
            throw new EchoException("Unsupported render option. Use --help for render options.", 2);
        }

        var destination = arguments.Get("output", null) ?? throw new EchoException("--output FILE.png is required.", 2);
        var cameraPath = arguments.Get("camera-file", null);
        if (cameraPath != null && arguments.Options.ContainsKey("view"))
        {
            throw new EchoException("Choose either --view or --camera-file.", 2);
        }

        var camera = cameraPath == null ? null : cameraReader.Read(cameraPath);
        var width = Dimension(arguments, "width", 1600);
        var defaultHeight = camera == null ? 1000 : (int)Math.Clamp(
            Math.Round((double)width * camera.PhotoHeight / camera.PhotoWidth), 1, 8192);
        var request = new ModelRenderRequest(ResolveInput(arguments), Path.GetFullPath(destination),
            width, Dimension(arguments, "height", defaultHeight),
            arguments.Get("view", "front")!, arguments.Get("mode", "textured")!)
        {
            Camera = camera,
            DensityScale = arguments.Get("density-scale", null),
            DensityUnit = arguments.Get("density-unit", null)
        };
        request.Validate();
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            var result = renderer.Render(request, cancellation.Token);
            if (camera != null)
            {
                result = result with
                {
                    View = "custom"
                };
            }

            output.Write(result);
        }
        catch (OperationCanceledException)
        {
            output.Error("Rendering cancelled. No image was published.", 130);
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }

        return 0;
    }

    private string ResolveInput(Arguments arguments)
    {
        var project = arguments.Get("project", null);
        if (project == null)
        {
            if (arguments.Words.Count != 2 || arguments.Options.ContainsKey("run"))
            {
                throw new EchoException("Use render FILE.glb or --project PATH render [--run RUN_ID].", 2);
            }

            return Path.GetFullPath(arguments.Words[1]);
        }

        if (arguments.Words.Count != 1)
        {
            throw new EchoException("Choose either --project PATH or a GLB file, not both.", 2);
        }

        var store = stores.Open(project);
        store.Load();
        var run = store.GetRun(arguments.Get("run", "latest")!);
        if (!run.Artifacts.TryGetValue("export", out var export))
        {
            throw new EchoException("The selected run has no exported model. Select an exported run with --run or process through export first.", 2);
        }

        var path = Path.GetFullPath(Path.Combine(store.PathFor(export), "cliff.glb"));
        var artifactRoot = Path.GetFullPath(store.PathFor("artifacts")) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(artifactRoot, StringComparison.Ordinal))
        {
            throw new EchoException("The run's export path is outside project artifacts.", 2);
        }

        return path;
    }

    private int Dimension(Arguments arguments, string key, int fallback)
    {
        var text = arguments.Get(key, null);
        if (text == null)
        {
            return fallback;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            throw new EchoException($"--{key} must be an integer from 1 to 8192.", 2);
        }

        return value;
    }
}
