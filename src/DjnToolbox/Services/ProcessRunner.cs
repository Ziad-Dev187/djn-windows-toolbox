using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace DjnToolbox.Services;

/// <summary>
/// Runs fixed system tools directly (no shell, no string-built commands).
/// Arguments are passed via ArgumentList, so user input can never inject
/// extra commands. Only executables from an internal allow-list run.
/// </summary>
public static class ProcessRunner
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "ipconfig.exe", "powercfg.exe", "cleanmgr.exe", "taskmgr.exe", "shutdown.exe",
        "sfc.exe", "dism.exe", "cscript.exe", "netsh.exe", "tracert.exe", "winget.exe",
        "pnputil.exe", "schtasks.exe", "dxdiag.exe", "notepad.exe", "explorer.exe",
        "services.msc", "devmgmt.msc", "diskmgmt.msc", "eventvwr.msc", "compmgmt.msc",
        "MpCmdRun.exe", "regedit.exe", "control.exe", "msinfo32.exe", "perfmon.exe",
        "SnippingTool.exe", "chkdsk.exe", "defrag.exe", "calc.exe",
        "UserAccountControlSettings.exe", "reg.exe", "rstrui.exe",
        "vssadmin.exe", "magnify.exe", "net.exe", "wsreset.exe", "powershell.exe",
        "bcdedit.exe", "nvidia-smi.exe", "sc.exe"
    };

    // WARNING for future edits: powershell.exe, reg.exe, net.exe, sc.exe,
    // bcdedit.exe and cscript.exe can do almost anything once running.
    // They are only safe here because every call site passes constant
    // arguments written in this codebase. Never pass user-typed text to
    // them, and never build their arguments by string interpolation
    // (the one debloat script interpolates a package name taken only
    // from the internal bloat list, never from the user).

    /// <summary>Folders a resolved tool is allowed to live in. The check
    /// is on the full resolved path, not just the file name, so a rooted
    /// path like C:\anything\powershell.exe is refused.</summary>
    private static string[] AllowedDirs()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return new[]
        {
            Environment.SystemDirectory,
            Path.Combine(windows, "SysWOW64"),
            Path.Combine(programFiles, "Windows Defender"),
            Path.Combine(programFiles, "NVIDIA Corporation")
        };
    }

    private static bool IsInAllowedDir(string fullPath)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.Equals(Path.GetDirectoryName(fullPath), windows,
                StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (string dir in AllowedDirs())
        {
            string prefix = Path.GetFullPath(dir)
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string Resolve(string exe)
    {
        string name = Path.GetFileName(exe);
        if (!Allowed.Contains(name))
            throw new InvalidOperationException($"Executable not allowed: {name}");
        if (Path.IsPathRooted(exe))
        {
            string full = Path.GetFullPath(exe);
            bool wingetAlias = name.Equals("winget.exe", StringComparison.OrdinalIgnoreCase)
                && IsWindowsAppsAlias(full);
            if ((!IsInAllowedDir(full) && !wingetAlias) || !File.Exists(full))
                throw new InvalidOperationException(
                    $"Executable path not allowed: {full}");
            if (wingetAlias) VerifyMicrosoft(full);
            return full;
        }
        // Bare name: look only in the known system locations, in order.
        // No PATH search, so nothing planted earlier in PATH can shadow
        // a system tool.
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var candidates = new List<string>
        {
            Path.Combine(Environment.SystemDirectory, name),
            Path.Combine(windows, "SysWOW64", name),
            Path.Combine(windows, name),
            Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI", name)
        };
        if (name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase))
            candidates.Insert(0, Path.Combine(Environment.SystemDirectory,
                "WindowsPowerShell", "v1.0", name));
        foreach (string candidate in candidates)
            if (File.Exists(candidate)) return candidate;
        // winget ships as a per-user app-execution alias. It is the one
        // user-writable location we accept, and only when Microsoft
        // signed the file found there.
        if (name.Equals("winget.exe", StringComparison.OrdinalIgnoreCase))
        {
            string alias = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WindowsApps", name);
            if (File.Exists(alias))
            {
                VerifyMicrosoft(alias);
                return alias;
            }
        }
        throw new InvalidOperationException(
            $"{name} was not found in the Windows system folders.");
    }

    private static bool IsWindowsAppsAlias(string fullPath)
    {
        string dir = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps");
        return string.Equals(Path.GetDirectoryName(fullPath), dir,
            StringComparison.OrdinalIgnoreCase);
    }

    private static void VerifyMicrosoft(string path)
    {
        string publisher = VerifyAuthenticode(path);
        if (!publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Refusing to run {Path.GetFileName(path)} signed by \"{publisher}\".");
    }

    /// <summary>Launch an installer the app itself downloaded into the
    /// user's Downloads folder (official-source fallback). The file must
    /// carry a valid Authenticode signature, and when the expected
    /// publisher is known the signing certificate must belong to them;
    /// anything else is refused instead of launched.</summary>
    public static void LaunchInstaller(string path, string? expectedPublisher = null)
    {
        string full = Path.GetFullPath(path);
        string downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(downloads, StringComparison.OrdinalIgnoreCase)
            || !full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(full))
            throw new InvalidOperationException("Installer path not allowed.");
        string publisher = VerifyAuthenticode(full);
        if (expectedPublisher != null
            && !publisher.Contains(expectedPublisher, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Installer publisher is \"{publisher}\", expected " +
                $"\"{expectedPublisher}\". Refusing to launch it.");
        Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
    }

    // WinVerifyTrust with the generic verify action: checks the embedded
    // signature and that the signing chain is trusted on this machine.
    private static readonly Guid GenericVerifyAction =
        new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint StructSize;
        [MarshalAs(UnmanagedType.LPWStr)] public string FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId,
        ref WinTrustData data);

    private static string VerifyAuthenticode(string path)
    {
        var fileInfo = new WinTrustFileInfo
        {
            StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            FilePath = path
        };
        IntPtr fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            var data = new WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustData>(),
                UiChoice = 2,          // WTD_UI_NONE
                RevocationChecks = 0,  // WTD_REVOKE_NONE (offline-safe)
                UnionChoice = 1,       // WTD_CHOICE_FILE
                FileInfo = fileInfoPtr,
                StateAction = 1        // WTD_STATEACTION_VERIFY
            };
            Guid action = GenericVerifyAction;
            int result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            data.StateAction = 2;      // WTD_STATEACTION_CLOSE
            WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            if (result != 0)
                throw new InvalidOperationException(
                    "Installer is not signed by a trusted publisher " +
                    $"(WinVerifyTrust 0x{result:X8}). Refusing to launch it.");
        }
        finally { Marshal.FreeHGlobal(fileInfoPtr); }
        using var cert = new X509Certificate2(
            X509Certificate.CreateFromSignedFile(path));
        return cert.GetNameInfo(X509NameType.SimpleName, false);
    }

    /// <summary>Run and capture output. Throws on timeout.</summary>
    public static async Task<string> RunCaptureAsync(string exe, string[] args, int timeoutSeconds = 120) =>
        (await RunCaptureWithExitAsync(exe, args, timeoutSeconds)).Output;

    /// <summary>Run, capture output and return the exit code too, so
    /// callers can judge success without matching localized text.</summary>
    public static async Task<(int ExitCode, string Output)> RunCaptureWithExitAsync(
        string exe, string[] args, int timeoutSeconds = 120)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Resolve(exe),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start " + exe);
        using var readCts = new CancellationTokenSource();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(readCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(readCts.Token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
            readCts.Cancel();
            throw new TimeoutException($"{exe} timed out after {timeoutSeconds}s");
        }
        // A child that inherited the pipes must not hang us after exit.
        readCts.CancelAfter(TimeSpan.FromSeconds(5));
        string output = "", error = "";
        try { output = (await stdoutTask).Trim(); } catch { /* pipe held open */ }
        try { error = (await stderrTask).Trim(); } catch { /* pipe held open */ }
        string combined = string.IsNullOrEmpty(error)
            ? output : output + Environment.NewLine + error;
        return (proc.ExitCode, combined);
    }

    /// <summary>Launch a GUI tool / settings page and return immediately.</summary>
    public static void Launch(string target, string[]? args = null, bool elevated = false)
    {
        bool isUri = target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)
                     || target.StartsWith("ms-screenclip:", StringComparison.OrdinalIgnoreCase)
                     || target.StartsWith("ms-windows-store:", StringComparison.OrdinalIgnoreCase);
        var psi = new ProcessStartInfo
        {
            FileName = isUri ? target : Resolve(target),
            UseShellExecute = true
        };
        if (args != null) foreach (var a in args) psi.ArgumentList.Add(a);
        if (elevated) psi.Verb = "runas";
        Process.Start(psi);
    }

    /// <summary>Run a fixed command in an elevated console the user can watch (SFC/DISM).</summary>
    public static void LaunchElevatedConsole(string exe, string[] args)
    {
        string resolved = Resolve(exe);
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            UseShellExecute = true,
            Verb = "runas"
        };
        // Fixed internal command only; arguments come from code, never
        // user text. Refuse anything that could break out of the
        // joined command line.
        foreach (string arg in args)
            if (arg.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '&'
                    || c == '|' || c == '^' || c == '%'))
                throw new InvalidOperationException("Argument not allowed: " + arg);
        psi.ArgumentList.Add("/k");
        psi.ArgumentList.Add(resolved + " " + string.Join(" ", args));
        Process.Start(psi);
    }
}
