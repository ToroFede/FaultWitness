using System.Runtime.InteropServices;

namespace FaultWitness.Platform.Windows;

public static class WindowsAppearance
{
    // SPI_GETCLIENTAREAANIMATION reads the accessibility preference without modifying it.
    public static bool ReduceMotion => SystemParametersInfo(0x1042, 0, out var enabled, 0) && enabled == 0;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}
