using System.Text.RegularExpressions;

namespace DjnToolbox.Services;

/// <summary>Selective winget updates. IDs are parsed from winget's own
/// table, validated against a strict pattern, and passed as separate
/// arguments with --exact; output text can never become a command.</summary>
public static partial class SelectiveUpdates
{
    public sealed record Update(
        string Name, string Id, string Current, string Available, string Source)
    {
        public string Label => $"{Name}  |  {Current} → {Available}  |  {Id}";
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+\-]{0,127}$")]
    private static partial Regex IdPattern();

    public static async Task<List<Update>> AvailableAsync()
    {
        var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
            "winget.exe",
            new[] { "upgrade", "--accept-source-agreements", "--disable-interactivity" },
            timeoutSeconds: 600);
        var updates = Parse(output);
        if (updates.Count == 0 && exitCode != 0)
            throw new InvalidOperationException(output);
        return updates;
    }

    public static List<Update> Parse(string output)
    {
        var lines = output.Replace("\r", "").Split('\n');
        int header = -1, idAt = -1, versionAt = -1, availableAt = -1, sourceAt = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int id = line.IndexOf("Id", StringComparison.Ordinal);
            int version = line.IndexOf("Version", StringComparison.Ordinal);
            int available = line.IndexOf("Available", StringComparison.Ordinal);
            if (id > 0 && version > id && available > version)
            {
                header = i;
                idAt = id;
                versionAt = version;
                availableAt = available;
                sourceAt = line.IndexOf("Source", StringComparison.Ordinal);
                break;
            }
        }
        if (header < 0) return new List<Update>();

        string Slice(string line, int start, int end)
        {
            if (start >= line.Length) return "";
            int length = (end > start ? Math.Min(end, line.Length) : line.Length) - start;
            return length > 0 ? line.Substring(start, length).Trim() : "";
        }

        var result = new List<Update>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(header + 1))
        {
            if (line.Trim().Length == 0
                || line.Trim().All(c => c == '-' || c == ' '))
                continue;
            string name = Slice(line, 0, idAt);
            string id = Slice(line, idAt, versionAt);
            string current = Slice(line, versionAt, availableAt);
            string available = Slice(line, availableAt,
                sourceAt > availableAt ? sourceAt : -1);
            string source = sourceAt > availableAt ? Slice(line, sourceAt, -1) : "";
            if (name.Length == 0 || !IdPattern().IsMatch(id)) continue;
            if (!seen.Add(id)) continue;
            result.Add(new Update(name, id, current, available, source));
        }
        return result;
    }

    public static async Task<(bool Ok, string Line)> UpgradeAsync(Update update)
    {
        if (!IdPattern().IsMatch(update.Id)
            || (update.Source.Length > 0 && !IdPattern().IsMatch(update.Source)))
            return (false, $"⚠️ {update.Name}: " + L.T(
                "معرف winget غير صالح، اترفض.", "invalid winget ID, refused."));
        try
        {
            var args = new List<string>
            {
                "upgrade", "--id", update.Id, "--exact",
                "--accept-source-agreements",
                "--accept-package-agreements",
                "--disable-interactivity"
            };
            if (update.Source.Length > 0)
            {
                args.Add("--source");
                args.Add(update.Source);
            }
            var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
                "winget.exe", args.ToArray(), timeoutSeconds: 1800);
            string tail = output.Split('\n')
                .Select(l => l.Trim())
                .LastOrDefault(l => l.Length > 0) ?? "";
            return exitCode == 0
                ? (true, $"✅ {update.Name}: {update.Current} → {update.Available}")
                : (false, $"⚠️ {update.Name} (exit {exitCode}): {tail}");
        }
        catch (Exception ex)
        {
            return (false, $"⚠️ {update.Name}: {ex.Message}");
        }
    }
}
