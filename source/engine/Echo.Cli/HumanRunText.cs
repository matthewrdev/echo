using System.Globalization;

namespace Echo.Cli;

public static class HumanRunText
{
    public static string Clean(string text) => new(text.Select(character => char.IsControl(character) ? ' ' : character).ToArray());

    public static string Progress(string stage, string message, long? completed, long? total, string unit)
    {
        var text = $"{Clean(stage)}: {Clean(message)}";
        if (completed >= 0 && total > 0)
        {
            var percent = Math.Clamp(100.0 * completed.Value / total.Value, 0, 100);
            text += string.Create(CultureInfo.InvariantCulture, $" ({percent:0}% · {completed:N0}/{total:N0} {Clean(unit)})");
        }

        return text;
    }
}
