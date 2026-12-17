using System.Runtime.InteropServices;

namespace FaultWitness.Platform;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2101", Justification = "The Objective-C runtime and GLib take UTF-8 C strings. All parameters use LPUTF8Str and constant names.")]
public static class PortableAppearance
{
    public static bool ReduceMotion()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var cls = GetClass("NSWorkspace");
                if (cls == 0) return false;
                var workspace = Message(cls, Selector("sharedWorkspace"));
                return workspace != 0 && BoolMessage(workspace, Selector("accessibilityDisplayShouldReduceMotion"));
            }
            if (!OperatingSystem.IsLinux()) return false;
            var source = GetSchemaSource();
            var schema = source == 0 ? 0 : LookupSchema(source, "org.gnome.desktop.interface", 1);
            if (schema == 0) return false;
            try
            {
                if (HasKey(schema, AnimationsKey) == 0) return false;
                var settings = OpenSettings(schema, 0, 0);
                if (settings == 0) return false;
                try { return GetBoolean(settings, AnimationsKey) == 0; }
                finally { ReleaseObject(settings); }
            }
            finally { ReleaseSchema(schema); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private const string AnimationsKey = "enable-animations";
    private const string Gio = "libgio-2.0.so.0";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjC, EntryPoint = "objc_getClass", ExactSpelling = true)]
    private static extern nint GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC, EntryPoint = "sel_registerName", ExactSpelling = true)]
    private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend", ExactSpelling = true)]
    private static extern nint Message(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool BoolMessage(nint receiver, nint selector);
    [DllImport(Gio, EntryPoint = "g_settings_schema_source_get_default", ExactSpelling = true)]
    private static extern nint GetSchemaSource();
    [DllImport(Gio, EntryPoint = "g_settings_schema_source_lookup", ExactSpelling = true)]
    private static extern nint LookupSchema(nint source, [MarshalAs(UnmanagedType.LPUTF8Str)] string id, int recursive);
    [DllImport(Gio, EntryPoint = "g_settings_schema_has_key", ExactSpelling = true)]
    private static extern int HasKey(nint schema, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [DllImport(Gio, EntryPoint = "g_settings_new_full", ExactSpelling = true)]
    private static extern nint OpenSettings(nint schema, nint backend, nint path);
    [DllImport(Gio, EntryPoint = "g_settings_get_boolean", ExactSpelling = true)]
    private static extern int GetBoolean(nint settings, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [DllImport(Gio, EntryPoint = "g_settings_schema_unref", ExactSpelling = true)]
    private static extern void ReleaseSchema(nint schema);
    [DllImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref", ExactSpelling = true)]
    private static extern void ReleaseObject(nint settings);
}
