using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace DjnToolbox.Services;

/// <summary>
/// Self-update from the project's own GitHub releases. Checks the latest
/// release, downloads the official zip, and hands over to a small updater
/// script that swaps the executable after this process exits.
/// </summary>
public static class SelfUpdate
{
    // Single source of truth: the assembly version, which comes from
    // <Version> in the csproj and is injected from the release tag in CI.
    // Never hard-code a version number here again.
    public static string CurrentVersion { get; } = Normalize(
        Assembly.GetExecutingAssembly().GetName().Version);

    /// <summary>Normalize to major.minor.patch so 1.4, 1.4.0 and
    /// 1.4.0.0 all compare equal and never trigger an update loop.</summary>
    private static string Normalize(Version? version) => version == null
        ? "0.0.0"
        : $"{version.Major}.{Math.Max(0, version.Minor)}.{Math.Max(0, version.Build)}";

    private static bool TryNormalize(string text, out Version version)
    {
        version = new Version(0, 0, 0);
        string clean = text.Trim().TrimStart('v', 'V');
        if (clean.Contains('-')) return false; // never offer prereleases
        int cut = clean.IndexOf('+');
        if (cut >= 0) clean = clean[..cut];
        if (Version.TryParse(clean, out var parsed))
        {
            version = new Version(parsed.Major, Math.Max(0, parsed.Minor),
                Math.Max(0, parsed.Build));
            return true;
        }
        version = new Version(0, 0, 0);
        return false;
    }
    private const string LatestReleaseApi =
        "https://api.github.com/repos/Ziad-Dev187/djn-windows-toolbox/releases/latest";

    public sealed record UpdateInfo(string Version, string DownloadUrl,
        string ReleaseUrl, string ZipName, string? ChecksumsUrl);

    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Djn-Updater");
        string json = await http.GetStringAsync(LatestReleaseApi);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!TryNormalize(tag, out var latest)
            || !TryNormalize(CurrentVersion, out var current)
            || latest <= current)
            return null;
        string version = Normalize(latest);
        string? downloadUrl = null;
        string zipName = "";
        string? checksumsUrl = null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            if (name.Equals("Djn-win-x64.zip", StringComparison.OrdinalIgnoreCase))
            {
                downloadUrl = asset.GetProperty("browser_download_url").GetString();
                zipName = name;
            }
            else if (name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
                checksumsUrl = asset.GetProperty("browser_download_url").GetString();
        }
        if (downloadUrl == null || checksumsUrl == null) return null;
        string releaseUrl = root.GetProperty("html_url").GetString() ?? "";
        return new UpdateInfo(version, downloadUrl, releaseUrl, zipName, checksumsUrl);
    }

    /// <summary>When the release carries a SHA256SUMS file, the zip must
    /// match its listed hash before anything is extracted. Releases
    /// without one still update (older releases), but a mismatch or a
    /// missing entry refuses the update and deletes the download.</summary>
    private static async Task VerifyChecksumAsync(HttpClient http,
        UpdateInfo update, string zipPath)
    {
        string sums = await http.GetStringAsync(update.ChecksumsUrl);
        string? expected = null;
        foreach (string line in sums.Split('\n'))
        {
            string[] parts = line.Trim().Split(
                new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2
                && parts[1].TrimStart('*').Equals(update.ZipName,
                    StringComparison.OrdinalIgnoreCase))
            {
                if (expected != null)
                    throw new InvalidOperationException(
                        "SHA256SUMS lists the update package twice.");
                expected = parts[0];
            }
        }
        string actual;
        await using (var stream = File.OpenRead(zipPath))
            actual = Convert.ToHexString(
                await SHA256.HashDataAsync(stream)).ToLowerInvariant();
        if (expected == null || expected.Length != 64
            || !actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(zipPath); } catch { /* best effort */ }
            throw new InvalidOperationException(
                "Update checksum does not match SHA256SUMS. " +
                "The download was deleted and nothing was changed.");
        }
    }

    /// <summary>Download the new version and launch the swap script.
    /// The caller should close the app right after this returns.</summary>
    public static async Task DownloadAndApplyAsync(UpdateInfo update)
    {
        string tempDir = Path.Combine(Path.GetTempPath(),
            "DjnUpdate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string zipPath = Path.Combine(tempDir, "Djn-update.zip");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Djn-Updater");
            using var response = await http.GetAsync(update.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > 500L * 1024 * 1024)
                throw new InvalidOperationException("Update package is too large.");
            await using (var file = File.Create(zipPath))
            await using (var input = await response.Content.ReadAsStreamAsync())
            {
                byte[] buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer)) > 0)
                {
                    total += read;
                    if (total > 500L * 1024 * 1024)
                        throw new InvalidOperationException(
                            "Update package is too large.");
                    await file.WriteAsync(buffer.AsMemory(0, read));
                }
            }
            await VerifyChecksumAsync(http, update, zipPath);
        }
        string extractDir = Path.Combine(tempDir, "extracted");
        if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
        FileTools.ExtractZipManaged(zipPath, extractDir);
        if (!File.Exists(Path.Combine(extractDir, "Djn.exe"))
            || new FileInfo(Path.Combine(extractDir, "Djn.exe")).Length == 0
            || !File.Exists(Path.Combine(extractDir, "djn_core.dll")))
            throw new InvalidOperationException(
                "Update package is invalid (Djn.exe or djn_core.dll missing). Nothing was changed.");

        string currentExe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot locate current executable.");
        string installDir = Path.GetDirectoryName(currentExe)!;
        string newExe = Path.Combine(extractDir, "Djn.exe");
        string newDll = Path.Combine(extractDir, "djn_core.dll");
        string currentDll = Path.Combine(installDir, "djn_core.dll");
        // cmd expands %VAR% inside the script, so a folder name with a
        // percent sign (like "100%") would corrupt every path. Refuse
        // and let the user update by hand from the release page.
        foreach (string path in new[] { currentExe, newExe, newDll, tempDir })
            if (path.Contains('%') || path.Contains('"'))
                throw new InvalidOperationException(
                    "Automatic update cannot run from a folder whose name " +
                    "contains % or a quote. Please download the new version " +
                    "from the release page and replace Djn.exe by hand. " +
                    "Nothing was changed.");
        string scriptPath = Path.Combine(tempDir, "update.cmd");
        string logPath = Path.Combine(tempDir, "update.log");
        string stagedExe = currentExe + ".new";
        string stagedDll = currentDll + ".new";
        string backupExe = currentExe + ".bak";
        string backupDll = currentDll + ".bak";
        // Stage beside the install first, verify the backup was really
        // made, then move into place. Any failure restores the backup
        // and leaves a log instead of silently launching a broken mix.
        string script = string.Join("\r\n",
            "@echo off",
            "setlocal DisableDelayedExpansion",
            $"echo Djn update started > \"{logPath}\"",
            $"copy /y \"{newExe}\" \"{stagedExe}\" >> \"{logPath}\" 2>&1",
            "if errorlevel 1 goto fail",
            $"copy /y \"{newDll}\" \"{stagedDll}\" >> \"{logPath}\" 2>&1",
            "if errorlevel 1 goto fail",
            $"copy /y \"{currentExe}\" \"{backupExe}\" >> \"{logPath}\" 2>&1",
            "if errorlevel 1 goto fail",
            $"if exist \"{currentDll}\" copy /y \"{currentDll}\" \"{backupDll}\" >> \"{logPath}\" 2>&1",
            "set /a tries=0",
            ":wait",
            "timeout /t 1 /nobreak >nul",
            $"move /y \"{stagedExe}\" \"{currentExe}\" >> \"{logPath}\" 2>&1",
            "if not errorlevel 1 goto dll",
            "set /a tries+=1",
            "if %tries% lss 30 goto wait",
            "goto restore",
            ":dll",
            $"move /y \"{stagedDll}\" \"{currentDll}\" >> \"{logPath}\" 2>&1",
            "if not errorlevel 1 goto launch",
            ":restore",
            $"echo Update failed, restoring backup >> \"{logPath}\"",
            $"copy /y \"{backupExe}\" \"{currentExe}\" >> \"{logPath}\" 2>&1",
            $"if exist \"{backupDll}\" copy /y \"{backupDll}\" \"{currentDll}\" >> \"{logPath}\" 2>&1",
            "goto launch",
            ":fail",
            $"echo Update staging failed >> \"{logPath}\"",
            ":launch",
            $"start \"\" \"{currentExe}\"",
            "del \"%~f0\"");
        await File.WriteAllTextAsync(scriptPath, script);
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Process.Start(new ProcessStartInfo(cmd, $"/c \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory
        });
    }
}
