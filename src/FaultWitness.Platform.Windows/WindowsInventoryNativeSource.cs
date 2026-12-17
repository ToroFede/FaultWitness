using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using FaultWitness.Core;
using Microsoft.Win32;

namespace FaultWitness.Platform.Windows;

internal interface IWindowsInventoryNativeSource
{
    InventoryGroup ReadDisplays(CancellationToken token);
    InventoryGroup ReadPower(CancellationToken token);
    InventoryGroup ReadGaming(CancellationToken token);
    InventoryGroup ReadSecureBoot(CancellationToken token);
    InventoryGroup ReadApplications(CancellationToken token);
    InventoryGroup ReadStartup(CancellationToken token);
}

internal sealed class WindowsInventoryNativeSource : IWindowsInventoryNativeSource
{
    private const int RowLimit = 2048;
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public InventoryGroup ReadDisplays(CancellationToken token) => WindowsDisplayInventory.Read(token);

    public InventoryGroup ReadApplications(CancellationToken token)
    {
        var groups = RegistryScopes.Select(scope => ReadSection(WindowsSystemInventory.Applications,
            scope.Source + @"\Uninstall", () => Applications(scope, token))).ToArray();
        return WindowsSystemInventory.Combine(WindowsSystemInventory.Applications, null, groups);
    }

    private static InventoryGroup Applications(InventoryRegistryScope scope, CancellationToken token)
    {
        using var root = RegistryKey.OpenBaseKey(scope.Hive, scope.View);
        using var uninstall = root.OpenSubKey(Uninstall, writable: false);
        var entries = uninstall?.GetSubKeyNames() ?? [];
        var devices = new List<InventoryDevice>();
        var isPartial = false;
        foreach (var name in entries.Order(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (devices.Count >= RowLimit)
            {
                isPartial = true;
                break;
            }
            try
            {
                using var entry = uninstall?.OpenSubKey(name, writable: false);
                if (entry is null || Number(entry, "SystemComponent") == 1) continue;
                var displayName = ReadText(entry, "DisplayName");
                if (displayName is null) continue;
                devices.Add(new(scope.Source + devices.Count, [
                    new("InventoryApplicationName", displayName),
                    Field("InventoryApplicationPublisher", ReadText(entry, "Publisher")),
                    Field("InventoryApplicationVersion", ReadText(entry, "DisplayVersion")),
                    WindowsSystemInventory.Label("InventoryScope", scope.ScopeKey)
                ]));
            }
            catch (Exception exception) when (SectionFailure(exception))
            {
                isPartial = true;
            }
        }
        return new(WindowsSystemInventory.Applications, devices) { IsPartial = isPartial };
    }

    public InventoryGroup ReadStartup(CancellationToken token)
    {
        var groups = new List<InventoryGroup>();
        foreach (var scope in RegistryScopes)
        foreach (var kind in new[] { "Run", "RunOnce" })
        {
            groups.Add(ReadSection(WindowsSystemInventory.Startup, scope.Source + @"\" + kind,
                () => StartupRegistry(scope, kind, token)));
        }

        groups.Add(ReadSection(WindowsSystemInventory.Startup, "Startup (current user)",
            () => StartupFolder(Environment.SpecialFolder.Startup, "InventoryCurrentUser", token)));
        groups.Add(ReadSection(WindowsSystemInventory.Startup, "Startup (all users)",
            () => StartupFolder(Environment.SpecialFolder.CommonStartup, "InventoryAllUsers", token)));

        return WindowsSystemInventory.Combine(WindowsSystemInventory.Startup, null, groups);
    }

    private static InventoryGroup StartupRegistry(InventoryRegistryScope scope, string kind, CancellationToken token)
    {
        using var root = RegistryKey.OpenBaseKey(scope.Hive, scope.View);
        using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\" + kind, writable: false);
        // Read value names only. Command lines can contain credentials and personal paths.
        return StartupEntries(key?.GetValueNames() ?? [], scope.Source + kind, scope.ScopeKey,
            kind == "Run" ? "InventoryStartupRun" : "InventoryStartupRunOnce", token);
    }

    private static InventoryGroup StartupFolder(Environment.SpecialFolder folder, string scope, CancellationToken token)
    {
        var path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(path)) return new(WindowsSystemInventory.Startup, []) { Availability = InventoryAvailability.Unavailable };
        var drive = Path.GetPathRoot(path);
        if (drive is null || drive.Length != 3 || new DriveInfo(drive).DriveType is not (DriveType.Fixed or DriveType.Removable))
            return new(WindowsSystemInventory.Startup, []) { Availability = InventoryAvailability.NotSupported };

        // Skip redirection through links. Never resolve a shortcut or open its target.
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
        {
            var attributes = directory.Attributes;
            if (attributes == (FileAttributes)(-1))
                return new(WindowsSystemInventory.Startup, []);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                return new(WindowsSystemInventory.Startup, []) { Availability = InventoryAvailability.NotSupported };
        }
        var entries = Directory.EnumerateFiles(path).Select(Path.GetFileName)
            .OfType<string>().Where(name => !name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase));
        return StartupEntries(entries, scope, scope, "InventoryStartupFolder", token);
    }

    private static InventoryGroup StartupEntries(IEnumerable<string> entries, string id, string scope, string kind, CancellationToken token)
    {
        var devices = new List<InventoryDevice>();
        foreach (var entry in entries.Take(RowLimit + 1))
        {
            token.ThrowIfCancellationRequested();
            if (devices.Count == RowLimit) return new(WindowsSystemInventory.Startup, devices) { IsPartial = true };
            devices.Add(new(id + devices.Count, [
                Field("InventoryStartupName", CleanText(entry)),
                WindowsSystemInventory.Label("InventoryScope", scope),
                WindowsSystemInventory.Label("InventoryStartupKind", kind)
            ]));
        }
        return new(WindowsSystemInventory.Startup, devices);
    }

    public InventoryGroup ReadGaming(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var user = Registry.CurrentUser;
        using var bar = user.OpenSubKey(@"Software\Microsoft\GameBar", writable: false);
        using var capture = user.OpenSubKey(@"System\GameConfigStore", writable: false);
        using var machine = Registry.LocalMachine;
        using var policy = machine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\GameDVR", writable: false);
        return new(WindowsSystemInventory.Gaming,
        [
            new("game-mode", [Flag("InventoryGameModePreference", Number(bar, "AutoGameModeEnabled"))]) { Source = @"HKCU\Software\Microsoft\GameBar" },
            new("game-capture", [Flag("InventoryGameCapturePreference", Number(capture, "GameDVR_Enabled"))]) { Source = @"HKCU\System\GameConfigStore" },
            new("game-policy", [Number(policy, "AllowGameDVR") switch
            {
                0 => WindowsSystemInventory.Label("InventoryGameDvrPolicy", "InventoryBlocked"),
                1 => WindowsSystemInventory.Label("InventoryGameDvrPolicy", "InventoryAllowed"),
                _ => WindowsSystemInventory.Missing("InventoryGameDvrPolicy")
            }]) { Source = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR" }
        ]);
    }

    public InventoryGroup ReadSecureBoot(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var root = Registry.LocalMachine;
        using var state = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", writable: false);
        return new(WindowsSystemInventory.Security, [new("secure-boot", [Flag("InventorySecureBoot", Number(state, "UEFISecureBootEnabled"))])]);
    }

    public InventoryGroup ReadPower(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = PowerGetActiveScheme(IntPtr.Zero, out var scheme);
        if (result != 0 || scheme == IntPtr.Zero)
            return new(WindowsSystemInventory.Power, []) { Availability = NativeStatus(result) };
        try
        {
            uint bytes = 0;
            result = PowerReadFriendlyName(IntPtr.Zero, scheme, IntPtr.Zero, IntPtr.Zero, null, ref bytes);
            if (result is not (0 or 234))
                return new(WindowsSystemInventory.Power, []) { Availability = NativeStatus(result) };
            if (bytes is 0 or > 2048)
                return new(WindowsSystemInventory.Power, []) { Availability = InventoryAvailability.Unavailable };
            var buffer = new byte[bytes];
            result = PowerReadFriendlyName(IntPtr.Zero, scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref bytes);
            if (result != 0 || bytes > buffer.Length)
                return new(WindowsSystemInventory.Power, []) { Availability = NativeStatus(result) };
            var name = CleanText(Encoding.Unicode.GetString(buffer, 0, (int)bytes).TrimEnd('\0'));
            return new(WindowsSystemInventory.Power, [new("power-plan", [Field("InventoryActivePowerPlan", name)])]);
        }
        finally
        {
            LocalFree(scheme);
        }
    }

    private static InventoryGroup ReadSection(string key, string source, Func<InventoryGroup> read)
    {
        try { return read() with { Source = source }; }
        catch (Exception exception) when (SectionFailure(exception))
        {
            return new(key, [])
            {
                Source = source,
                Availability = exception is UnauthorizedAccessException or SecurityException
                    ? InventoryAvailability.AccessDenied : InventoryAvailability.Unavailable
            };
        }
    }

    private static bool SectionFailure(Exception exception) => exception is IOException or UnauthorizedAccessException or SecurityException;

    private static int? Number(RegistryKey? key, string field) =>
        key?.GetValue(field, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is int value ? value : null;

    private static string? ReadText(RegistryKey key, string field) =>
        CleanText(key.GetValue(field, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);

    internal static string? CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return new string(value.Trim().Take(512).Select(character => char.IsControl(character) ? ' ' : character).ToArray());
    }

    private static InventoryField Field(string key, string? value) =>
        value is null ? WindowsSystemInventory.Missing(key) : new(key, value);

    private static InventoryField Flag(string key, int? flag) => flag switch
    {
        0 => WindowsSystemInventory.State(key, false),
        1 => WindowsSystemInventory.State(key, true),
        _ => WindowsSystemInventory.Missing(key)
    };

    internal static InventoryAvailability NativeStatus(uint error) => error switch
    {
        5 => InventoryAvailability.AccessDenied,
        50 or 120 => InventoryAvailability.NotSupported,
        _ => InventoryAvailability.Unavailable
    };

    private sealed record InventoryRegistryScope(RegistryHive Hive, RegistryView View, string Source, string ScopeKey);

    private static InventoryRegistryScope[] RegistryScopes => Environment.Is64BitOperatingSystem
        ? [
            new(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM (64-bit)", "InventoryAllUsers"),
            new(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM (32-bit)", "InventoryAllUsers"),
            new(RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU", "InventoryCurrentUser")
        ]
        : [
            new(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM", "InventoryAllUsers"),
            new(RegistryHive.CurrentUser, RegistryView.Registry32, "HKCU", "InventoryCurrentUser")
        ];

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetActiveScheme(IntPtr userRoot, out IntPtr activeScheme);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerReadFriendlyName(IntPtr userRoot, IntPtr scheme, IntPtr subgroup, IntPtr setting,
        [Out] byte[]? buffer, ref uint bytes);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr pointer);
}
