namespace Echo.Mobile;

public sealed record MobileDepthSummary(int Width, int Height, int SupportedSamples, int TotalSamples, float Near, float Far);
