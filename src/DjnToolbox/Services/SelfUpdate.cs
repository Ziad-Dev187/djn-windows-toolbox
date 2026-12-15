using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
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

    public sealed record UpdateInfo(string Version, string DownloadUrl, string ReleaseUrl);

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
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                downloadUrl = asset.GetProperty("browser_download_url").GetString();
        }
        if (downloadUrl == null) return null;
        string releaseUrl = root.GetProperty("html_url").GetString() ?? "";
        return new UpdateInfo(version, downloadUrl, releaseUrl);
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
            byte[] bytes = await http.GetByteArrayAsync(update.DownloadUrl);
            await File.WriteAllBytesAsync(zipPath, bytes);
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
        string scriptPath = Path.Combine(tempDir, "update.cmd");
        string script = string.Join("\r\n",
            "@echo off",
            "timeout /t 2 /nobreak >nul",
            $"copy /y \"{Path.Combine(extractDir, "Djn.exe")}\" \"{currentExe}\" >nul",
            $"if exist \"{Path.Combine(extractDir, "djn_core.dll")}\" copy /y \"{Path.Combine(extractDir, "djn_core.dll")}\" \"{Path.Combine(installDir, "djn_core.dll")}\" >nul",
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
