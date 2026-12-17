namespace Echo.Handoff;

public sealed record HandoffProgress(long Sequence, int ActiveRequests, int ActiveUploads, long ReceivedBytes,
    int ConfirmedPhotos, int FailedUploads, string Activity, bool Failed);
