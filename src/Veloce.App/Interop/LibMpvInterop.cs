using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Veloce.App.Interop;

public static class LibMpvInterop
{
    private const string DllName = "mpv-2.dll";
    private static readonly object _availabilityLock = new();
    private static bool? _cachedAvailable;
    private static IntPtr _cachedHandle;

    static LibMpvInterop()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LibMpvInterop).Assembly, (name, assembly, path) =>
            {
                if (name == DllName || name == "libmpv-2.dll" || name == "mpv-1.dll")
                {
                    if (TryGetCachedHandle(out var resolved))
                    {
                        return resolved;
                    }
                }
                return IntPtr.Zero;
            });
        }
        catch
        {
            // Ignore if resolver cannot be registered
        }
    }

    private static bool TryGetCachedHandle(out IntPtr handle)
    {
        lock (_availabilityLock)
        {
            if (_cachedHandle != IntPtr.Zero)
            {
                handle = _cachedHandle;
                return true;
            }

            if (TryLoadMpvLibrary(out var loaded) && loaded != IntPtr.Zero)
            {
                _cachedHandle = loaded;
                _cachedAvailable = true;
                handle = loaded;
                return true;
            }

            _cachedAvailable = false;
            handle = IntPtr.Zero;
            return false;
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

    private static bool TryLoadMpvLibrary(out IntPtr handle)
    {
        handle = IntPtr.Zero;

        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var p1 = Path.Combine(baseDir, "mpv-2.dll");
        if (File.Exists(p1) && NativeLibrary.TryLoad(p1, out handle)) return true;

        var p2 = Path.Combine(baseDir, "libmpv-2.dll");
        if (File.Exists(p2) && NativeLibrary.TryLoad(p2, out handle)) return true;

        var appCtxDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(appCtxDir) && !appCtxDir.Equals(baseDir, StringComparison.OrdinalIgnoreCase))
        {
            var p3 = Path.Combine(appCtxDir, "mpv-2.dll");
            if (File.Exists(p3) && NativeLibrary.TryLoad(p3, out handle)) return true;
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
                    if (File.Exists(p4) && NativeLibrary.TryLoad(p4, out handle)) return true;
                }
            }
        }
        catch { }

        try
        {
            var tempNet = Path.Combine(Path.GetTempPath(), ".net", "VELOCE");
            if (Directory.Exists(tempNet))
            {
                var mpvFiles = Directory.GetFiles(tempNet, "mpv-2.dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc);
                foreach (var mpvFile in mpvFiles)
                {
                    if (File.Exists(mpvFile) && NativeLibrary.TryLoad(mpvFile, out handle))
                    {
                        return true;
                    }
                }
            }
        }
        catch { }

        return NativeLibrary.TryLoad(DllName, out handle) ||
               NativeLibrary.TryLoad("libmpv-2.dll", out handle) ||
               NativeLibrary.TryLoad("mpv-1.dll", out handle);
    }

    public static bool IsMpvAvailable()
    {
        lock (_availabilityLock)
        {
            if (_cachedAvailable.HasValue)
            {
                return _cachedAvailable.Value;
            }

            try
            {
                return TryGetCachedHandle(out _);
            }
            catch
            {
                _cachedAvailable = false;
                return false;
            }
        }
    }
}
