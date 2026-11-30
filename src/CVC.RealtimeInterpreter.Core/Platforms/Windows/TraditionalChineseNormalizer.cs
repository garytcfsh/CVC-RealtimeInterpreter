using System.Runtime.InteropServices;
using System.Text;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Core.Platforms.Windows;

public sealed class TraditionalChineseNormalizer : ITranscriptNormalizer
{
    public string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        // Include the terminating NUL in both native calls; StringBuilder marshaling
        // expects termination rather than an explicit returned character count.
        int size = LCMapStringEx("zh-TW", 0x04000000, text, -1, null, 0, IntPtr.Zero, IntPtr.Zero, 0);
        if (size == 0)
        {
            throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.Stt);
        }

        StringBuilder result = new(size);
        if (LCMapStringEx("zh-TW", 0x04000000, text, -1, result, size, IntPtr.Zero, IntPtr.Zero, 0) == 0)
        {
            throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.Stt);
        }

        return result.ToString();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        StringBuilder? destination, int destinationLength, IntPtr version, IntPtr reserved, nint sortHandle);
}
