using Echo.Models;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Alignment;

public interface ILensRectifier
{
    void Rectify(RunContext context, string directory, ReconstructionScene scene, LensCalibration calibration);
}
