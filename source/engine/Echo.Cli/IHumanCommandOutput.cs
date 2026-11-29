using Echo.Models;

namespace Echo.Cli;

public interface IHumanCommandOutput
{
    HumanRunProgress CreateProgress();
    void Write(RunData run, string projectRoot);
    void Error(string message, int exitCode);
}
