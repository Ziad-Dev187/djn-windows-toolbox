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
        string clean = text.Trim().TrimStart('v', 'V');
        int cut = clean.IndexOfAny(new[] { '-', '+' });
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
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                downloadUrl = asset.GetProperty("browser_download_url").GetString();
                zipName = name;
            }
            else if (name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
                checksumsUrl = asset.GetProperty("browser_download_url").GetString();
        }
        if (downloadUrl == null) return null;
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
                expected = parts[0];
        }
        string actual;
        await using (var stream = File.OpenRead(zipPath))
            actual = Convert.ToHexString(
                await SHA256.HashDataAsync(stream)).ToLowerInvariant();
        if (expected == null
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
        string tempDir = Path.Combine(Path.GetTempPath(), "DjnUpdate");
        Directory.CreateDirectory(tempDir);
        string zipPath = Path.Combine(tempDir, "Djn-update.zip");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Djn-Updater");
            using var response = await http.GetAsync(update.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using (var file = File.Create(zipPath))
                await response.Content.CopyToAsync(file);
            if (update.ChecksumsUrl != null)
                await VerifyChecksumAsync(http, update, zipPath);
        }
        string extractDir = Path.Combine(tempDir, "extracted");
        if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
        FileTools.ExtractZipManaged(zipPath, extractDir);
        if (!File.Exists(Path.Combine(extractDir, "Djn.exe")))
            throw new InvalidOperationException(
                "Update package is invalid (Djn.exe missing). Nothing was changed.");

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
        // Retry while the old exe is still locked, keep the previous exe
        // as Djn.exe.bak, and restore it if the swap never succeeds so
        // the user is never left with a half-copied program.
        string script = string.Join("\r\n",
            "@echo off",
            "setlocal DisableDelayedExpansion",
            $"copy /y \"{currentExe}\" \"{currentExe}.bak\" >nul 2>&1",
            "set /a tries=0",
            ":wait",
            "timeout /t 1 /nobreak >nul",
            $"copy /y \"{newExe}\" \"{currentExe}\" >nul 2>&1",
            "if not errorlevel 1 goto swapped",
            "set /a tries+=1",
            "if %tries% lss 30 goto wait",
            $"copy /y \"{currentExe}.bak\" \"{currentExe}\" >nul 2>&1",
            "goto launch",
            ":swapped",
            $"if exist \"{newDll}\" copy /y \"{newDll}\" \"{currentDll}\" >nul 2>&1",
            ":launch",
            $"start \"\" \"{currentExe}\"",
            "del \"%~f0\"");
        await File.WriteAllTextAsync(scriptPath, script);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }
}
