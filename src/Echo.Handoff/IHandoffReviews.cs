namespace Echo.Handoff;

public interface IHandoffReviews
{
    IReadOnlyList<HandoffRun> Runs(string project, string projectId);
    HandoffReview Review(string project, string projectId, string runId);
    string Model(string project, string projectId, string runId);
    byte[] Thumbnail(string project, string projectId, string runId, string imageId);
}
