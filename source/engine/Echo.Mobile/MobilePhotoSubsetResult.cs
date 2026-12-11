namespace Echo.Mobile;

public sealed class MobilePhotoSubsetResult
{
    public List<string> KeptPaths { get; set; } = [];
    public string AlgorithmVersion { get; set; } = "";
    public string Explanation { get; set; } = "";
}
