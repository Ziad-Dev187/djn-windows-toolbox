using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DjnToolbox.Services;

/// <summary>
/// Bridge to the Rust native core (djn_core.dll): secure deletion, file
/// hashing and integrity checks in compiled, stripped native code.
/// Every call degrades gracefully to a managed fallback when the DLL is
/// absent (e.g. a source-only build), so the app never hard-depends on it.
/// </summary>
public static class NativeCore
{
    private const string Dll = "djn_core.dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int djn_core_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int djn_sha256_file(string path, StringBuilder outHex, int outCapacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int djn_secure_delete(string path);

    private static bool? _available;

    public static bool Available
    {
        get
        {
            _available ??= File.Exists(Path.Combine(AppContext.BaseDirectory, Dll));
            return _available.Value;
        }
    }

    public static string Version()
    {
        if (!Available) return "managed fallback";
        try
        {
            int v = djn_core_version();
            return $"rust core v{v / 100}.{(v / 10) % 10}.{v % 10}";
        }
        catch { return "managed fallback"; }
    }

    public static string? Sha256File(string path)
    {
        if (!Available) return null;
        try
        {
            var sb = new StringBuilder(65);
            return djn_sha256_file(path, sb, sb.Capacity) == 0 ? sb.ToString() : null;
        }
        catch { return null; }
    }

    public static bool SecureDelete(string path)
    {
        if (!Available) return false;
        try { return djn_secure_delete(path) == 0; }
        catch { return false; }
    }
}
