namespace Echo.Mobile;

public sealed class MobileAlignmentCheckpoint
{
    public string SettingsKey { get; set; } = "";
    public string SceneKey { get; set; } = "";
    public List<string> PhotoOrder { get; set; } = [];
    public Dictionary<string, string> Photos { get; set; } = new(StringComparer.Ordinal);
}
