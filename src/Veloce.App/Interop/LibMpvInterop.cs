using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Veloce.App.Interop;

public static class LibMpvInterop
{
    private const string DllName = "mpv-2.dll";

    static LibMpvInterop()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LibMpvInterop).Assembly, (name, assembly, path) =>
            {
                if (name == DllName || name == "libmpv-2.dll" || name == "mpv-1.dll")
                {
                    var baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    var p1 = Path.Combine(baseDir, "mpv-2.dll");
                    if (File.Exists(p1) && NativeLibrary.TryLoad(p1, out var h1)) return h1;

                    var p2 = Path.Combine(baseDir, "libmpv-2.dll");
                    if (File.Exists(p2) && NativeLibrary.TryLoad(p2, out var h2)) return h2;

                    var appCtxDir = AppContext.BaseDirectory;
                    if (!string.IsNullOrEmpty(appCtxDir) && !appCtxDir.Equals(baseDir, StringComparison.OrdinalIgnoreCase))
                    {
                        var p3 = Path.Combine(appCtxDir, "mpv-2.dll");
                        if (File.Exists(p3) && NativeLibrary.TryLoad(p3, out var h3)) return h3;
                    }

                    try
                    {
                        var procPath = Environment.ProcessPath;
                        if (!string.IsNullOrEmpty(procPath))
                        {
                            var procDir = Path.GetDirectoryName(procPath);
                            if (!string.IsNullOrEmpty(procDir))
                            {
                                var p4 = Path.Combine(procDir, "mpv-2.dll");
                                if (File.Exists(p4) && NativeLibrary.TryLoad(p4, out var h4)) return h4;
                            }
                        }
                    }
                    catch { }

                    try
                    {
                        var tempNet = Path.Combine(Path.GetTempPath(), ".net", "VELOCE");
                        if (Directory.Exists(tempNet))
                        {
                            var mpvFiles = Directory.GetFiles(tempNet, "mpv-2.dll", SearchOption.AllDirectories);
                            if (mpvFiles.Length > 0 && File.Exists(mpvFiles[0]) && NativeLibrary.TryLoad(mpvFiles[0], out var hExt))
                            {
                                return hExt;
                            }
                        }
                    }
                    catch { }

                    if (NativeLibrary.TryLoad(DllName, out var h5)) return h5;
                    if (NativeLibrary.TryLoad("libmpv-2.dll", out var h6)) return h6;
                }
                return IntPtr.Zero;
            });
        }
        catch
        {
            // Ignore if resolver cannot be registered
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mpv_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_initialize(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_option_string(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_command(IntPtr handle, IntPtr[] args);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_command_string(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string args);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_property_string(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mpv_get_property_string(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_free(IntPtr data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_terminate_destroy(IntPtr handle);

    /// <summary>Returns a pointer to an mpv_event (owned by mpv). timeout=0 → non-blocking.</summary>
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mpv_wait_event(IntPtr handle, double timeout);

    /// <summary>Reads mpv_event.event_id (first int field of the struct).</summary>
    public static int ReadEventId(IntPtr eventPtr) =>
        eventPtr == IntPtr.Zero ? 0 : Marshal.ReadInt32(eventPtr);

    public static int MpvCommand(IntPtr handle, params string[] args)
    {
        if (handle == IntPtr.Zero || args == null || args.Length == 0) return -1;

        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            }
            ptrs[args.Length] = IntPtr.Zero; // Null-terminated array required by libmpv

            return mpv_command(handle, ptrs);
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (ptrs[i] != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(ptrs[i]);
                }
            }
        }
    }

    public static bool IsMpvAvailable()
    {
        try
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var p1 = Path.Combine(baseDir, "mpv-2.dll");
            var p2 = Path.Combine(baseDir, "libmpv-2.dll");

            if (File.Exists(p1) && NativeLibrary.TryLoad(p1, out var h1)) return true;
            if (File.Exists(p2) && NativeLibrary.TryLoad(p2, out var h2)) return true;

            var appCtxDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(appCtxDir) && !appCtxDir.Equals(baseDir, StringComparison.OrdinalIgnoreCase))
            {
                var p3 = Path.Combine(appCtxDir, "mpv-2.dll");
                if (File.Exists(p3) && NativeLibrary.TryLoad(p3, out var h3)) return true;
            }

            try
            {
                var procPath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(procPath))
                {
                    var procDir = Path.GetDirectoryName(procPath);
                    if (!string.IsNullOrEmpty(procDir))
                    {
                        var p4 = Path.Combine(procDir, "mpv-2.dll");
                        if (File.Exists(p4) && NativeLibrary.TryLoad(p4, out var h4)) return true;
                    }
                }
            }
            catch { }

            try
            {
                var tempNet = Path.Combine(Path.GetTempPath(), ".net", "VELOCE");
                if (Directory.Exists(tempNet))
                {
                    var mpvFiles = Directory.GetFiles(tempNet, "mpv-2.dll", SearchOption.AllDirectories);
                    if (mpvFiles.Length > 0 && File.Exists(mpvFiles[0]) && NativeLibrary.TryLoad(mpvFiles[0], out var hExt))
                    {
                        return true;
                    }
                }
            }
            catch { }

            return NativeLibrary.TryLoad(DllName, out var handle) ||
                   NativeLibrary.TryLoad("libmpv-2.dll", out handle) ||
                   NativeLibrary.TryLoad("mpv-1.dll", out handle);
        }
        catch
        {
            return false;
        }
    }
}
