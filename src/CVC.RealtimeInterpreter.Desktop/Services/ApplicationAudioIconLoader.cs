using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CVC.RealtimeInterpreter.Core.Audio;

namespace CVC.RealtimeInterpreter.Desktop.Services;

internal static class ApplicationAudioIconLoader
{
    public static ImageSource? Load(ApplicationAudioInputId id)
    {
        try
        {
            using Process process = Process.GetProcessById(id.ProcessId);
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != id.StartTimeTicks ||
                process.MainModule?.FileName is not string path)
            {
                return null;
            }

            // SHGFI_ICON | SHGFI_SMALLICON. Release the returned icon after copying it.
            if (SHGetFileInfo(path, 0, out ShellFileInfo info,
                (uint)Marshal.SizeOf<ShellFileInfo>(), 0x100 | 0x1) == IntPtr.Zero || info.Icon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                BitmapSource image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(16, 16));
                image.Freeze();
                return image;
            }
            finally
            {
                DestroyIcon(info.Icon);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or
            Win32Exception or System.Security.SecurityException or NotSupportedException or COMException)
        {
            // Exited and protected processes keep the generic app icon.
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, out ShellFileInfo info,
        uint size, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
