using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace KeryxControl.Infrastructure;

internal static class WindowsAppearance
{
    internal static void UseDarkCaption(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;

        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            var attribute = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18985) ? 20 : 19;
            var enabled = 1;
            _ = DwmSetWindowAttribute(handle, attribute, in enabled, sizeof(int));
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}
