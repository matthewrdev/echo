namespace Echo.Matching;

public readonly record struct CapturePairCandidate(
    int ImageIndex,
    string ImageId,
    double Distance,
    double ProximityCost,
    double? OverlapScore,
    double ViewPriority,
    bool DifferentElevationOrTilt);
