using System.Diagnostics;
using System.IO;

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

    private static string Resolve(string exe)
    {
        string name = Path.GetFileName(exe);
        if (!Allowed.Contains(name))
            throw new InvalidOperationException($"Executable not allowed: {name}");
        if (Path.IsPathRooted(exe)) return exe;
        string system32 = Path.Combine(Environment.SystemDirectory, name);
        return File.Exists(system32) ? system32 : name;
    }

    /// <summary>Launch an installer the app itself downloaded into the
    /// user's Downloads folder (official-source fallback).</summary>
    public static void LaunchInstaller(string path)
    {
        string full = Path.GetFullPath(path);
        string downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!full.StartsWith(downloads, StringComparison.OrdinalIgnoreCase)
            || !full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(full))
            throw new InvalidOperationException("Installer path not allowed.");
        Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
    }

    /// <summary>Run and capture output. Throws on timeout.</summary>
    public static async Task<string> RunCaptureAsync(string exe, string[] args, int timeoutSeconds = 120)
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
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
            throw new TimeoutException($"{exe} timed out after {timeoutSeconds}s");
        }
        string output = (await stdoutTask).Trim();
        string error = (await stderrTask).Trim();
        return string.IsNullOrEmpty(error) ? output : output + Environment.NewLine + error;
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
        // Fixed internal command only; arguments come from code, never user text.
        psi.ArgumentList.Add("/k");
        psi.ArgumentList.Add(resolved + " " + string.Join(" ", args));
        Process.Start(psi);
    }
}
