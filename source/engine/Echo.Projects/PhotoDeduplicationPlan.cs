namespace Echo.Projects;

public sealed record PhotoDeduplicationPlan(
    int Revision,
    int EnabledBefore,
    IReadOnlyList<PhotoDuplicateGroup> Groups)
{
    public string AlgorithmVersion => "photo-trimming-v2";
    public string ProjectId { get; init; } = "";
    public PhotoTrimmingScale? Scale
    {
        get; init;
    }
    public int DuplicateCount => Groups.Sum(group => group.Duplicates.Count);
    public int EnabledAfter => EnabledBefore - DuplicateCount;
}
