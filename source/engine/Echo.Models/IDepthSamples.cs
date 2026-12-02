namespace Echo.Models;

public interface IDepthSamples
{
    int Count
    {
        get;
    }
    float DepthAt(int index);
    void ReadDepth(int start, Span<float> destination);
    float ConfidenceAt(int index);
    void ReadConfidence(int start, Span<float> destination)
    {
        for (var index = 0; index < destination.Length; index++)
        {
            destination[index] = ConfidenceAt(start + index);
        }
    }
}
