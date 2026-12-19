using Echo.Cli;
using Echo.Composition;
using Echo.ImageProjection;
using Echo.Rendering;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
var services = new ServiceCollection();
services
    .AddEchoEngine()
    .AddImageProjection()
    .AddRendering()
    .AddCli();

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
