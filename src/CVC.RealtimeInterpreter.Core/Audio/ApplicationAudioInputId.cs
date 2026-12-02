using System.Globalization;

namespace CVC.RealtimeInterpreter.Core.Audio;

/// <summary>A process instance, rather than a reusable Windows process ID.</summary>
public sealed record ApplicationAudioInputId(int ProcessId, long StartTimeTicks)
{
    private const string Prefix = "app-audio:";

    public override string ToString() => FormattableString.Invariant($"{Prefix}{ProcessId}:{StartTimeTicks}");

    public static bool TryParse(string value, out ApplicationAudioInputId? result)
    {
        result = null;
        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = value[Prefix.Length..].Split(':');
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int processId) || processId <= 0 ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) || ticks <= 0)
        {
            return false;
        }

        result = new(processId, ticks);
        return true;
    }
}
