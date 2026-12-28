using System.IO;
using SharpCompress.Archives;
using SharpCompress.Writers;
using SharpCompress.Common;
using System.Security.Cryptography;
using System.Text.Json;

namespace DjnToolbox.Services;

/// <summary>File organization, analysis, backup and secure deletion.</summary>
public static class FileTools
{
    private static readonly Dictionary<string, string[]> Categories = new()
    {
        ["Images"] = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico" },
        ["Videos"] = new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm" },
        ["Audio"] = new[] { ".mp3", ".wav", ".flac", ".ogg", ".m4a" },
        ["Documents"] = new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md" },
        ["Archives"] = new[] { ".zip", ".rar", ".7z", ".tar", ".gz" },
        ["Programs"] = new[] { ".exe", ".msi", ".apk" }
    };

    /// <summary>Refuse to reorganize or rename inside system and
    /// program folders, where moving files breaks installed software.</summary>
    public static void GuardUserFolder(string folder)
    {
        string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        string? root = Path.GetPathRoot(full);
        if (root != null && full.Equals(
                root.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Refusing to reorganize a whole drive. Pick a normal folder.");
        var blocked = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        foreach (string dir in blocked)
        {
            if (string.IsNullOrEmpty(dir)) continue;
            string prefix = Path.GetFullPath(dir)
                .TrimEnd(Path.DirectorySeparatorChar);
            if (full.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(prefix + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Refusing to reorganize a system or program folder: " + full);
        }
    }

    private static string JournalDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DjnToolbox", "journals");

    /// <summary>Record every move so the last organize/rename can be
    /// undone. Returns the journal path, or null if nothing moved.</summary>
    private static string? WriteJournal(List<(string From, string To)> moves)
    {
        if (moves.Count == 0) return null;
        Directory.CreateDirectory(JournalDir);
        string path = Path.Combine(JournalDir,
            $"moves-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(
            moves.Select(m => new[] { m.From, m.To }).ToList()));
        return path;
    }

    /// <summary>Undo the most recent organize/rename journal: move
    /// everything back, skipping anything that no longer fits.</summary>
    public static (int Restored, int Skipped) UndoLastMoves()
    {
        if (!Directory.Exists(JournalDir)) return (0, 0);
        string? latest = Directory.EnumerateFiles(JournalDir, "moves-*.json")
            .OrderByDescending(f => f).FirstOrDefault();
        if (latest == null) return (0, 0);
        var moves = JsonSerializer.Deserialize<List<string[]>>(
            File.ReadAllText(latest)) ?? new List<string[]>();
        int restored = 0, skipped = 0;
        foreach (string[] move in moves.AsEnumerable().Reverse())
        {
            try
            {
                if (move.Length != 2 || !File.Exists(move[1])
                    || File.Exists(move[0]))
                {
                    skipped++;
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(move[0])!);
                File.Move(move[1], move[0]);
                restored++;
            }
            catch { skipped++; }
        }
        try { File.Delete(latest); } catch { /* already gone */ }
        return (restored, skipped);
    }

    public static Dictionary<string, List<FileInfo>> OrganizePlan(string folder)
    {
        GuardUserFolder(folder);
        var plan = new Dictionary<string, List<FileInfo>>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                continue; // never move links
            string category = "Other";
            foreach (var (name, exts) in Categories)
                if (exts.Contains(file.Extension.ToLowerInvariant())) { category = name; break; }
            if (!plan.TryGetValue(category, out var list)) plan[category] = list = new List<FileInfo>();
            list.Add(file);
        }
        return plan;
    }

    public static int ExecuteOrganize(string folder, Dictionary<string, List<FileInfo>> plan)
    {
        GuardUserFolder(folder);
        var moves = new List<(string, string)>();
        foreach (var (category, files) in plan)
        {
            string dest = Path.Combine(folder, category);
            Directory.CreateDirectory(dest);
            foreach (var file in files)
            {
                string target = Path.Combine(dest, file.Name);
                if (File.Exists(target))
                    target = Path.Combine(dest, $"{file.Name[..^file.Extension.Length]}_{DateTime.Now:HHmmss}{file.Extension}");
                try
                {
                    File.Move(file.FullName, target);
                    moves.Add((file.FullName, target));
                }
                catch { /* locked */ }
            }
        }
        WriteJournal(moves);
        return moves.Count;
    }

    public static List<FileInfo> LargestFiles(string folder, int count)
    {
        var result = new List<FileInfo>();
        foreach (var path in SafeEnumerateFiles(folder))
        {
            try { result.Add(new FileInfo(path)); } catch { /* vanished */ }
        }
        return result.OrderByDescending(f => f.Length).Take(count).ToList();
    }

    public static IEnumerable<string> SafeEnumerateFiles(string folder)
    {
        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            string[] files = Array.Empty<string>(), dirs = Array.Empty<string>();
            try { files = Directory.GetFiles(current); } catch { /* denied */ }
            try { dirs = Directory.GetDirectories(current); } catch { /* denied */ }
            foreach (var f in files) yield return f;
            foreach (var d in dirs)
            {
                try
                {
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) stack.Push(d);
                }
                catch { /* denied */ }
            }
        }
    }

    /// <summary>Duplicate groups by content hash. Report only, never deletes.</summary>
    public static List<List<FileInfo>> FindDuplicates(string folder)
    {
        var bySize = new Dictionary<long, List<FileInfo>>();
        foreach (var path in SafeEnumerateFiles(folder))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Length == 0) continue;
                if (!bySize.TryGetValue(info.Length, out var list)) bySize[info.Length] = list = new List<FileInfo>();
                list.Add(info);
            }
            catch { /* vanished */ }
        }
        var groups = new List<List<FileInfo>>();
        foreach (var sameSize in bySize.Values.Where(l => l.Count > 1))
        {
            var byHash = new Dictionary<string, List<FileInfo>>();
            foreach (var file in sameSize)
            {
                try
                {
                    string hash = Sha256File(file.FullName);
                    if (!byHash.TryGetValue(hash, out var list)) byHash[hash] = list = new List<FileInfo>();
                    list.Add(file);
                }
                catch { /* locked */ }
            }
            groups.AddRange(byHash.Values.Where(l => l.Count > 1));
        }
        return groups;
    }

    public static string Sha256File(string path)
    {
        // Prefer the Rust core when present; fall back to managed SHA-256.
        string? native = NativeCore.Sha256File(path);
        if (native != null) return native;
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static string Sha256Text(string text) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    public static string BackupFolderToZip(string folder, string destinationFolder)
    {
        string name = $"{new DirectoryInfo(folder).Name}-backup-{DateTime.Now:yyyyMMdd-HHmm}.zip";
        string dest = Path.Combine(destinationFolder, name);
        using var stream = File.Create(dest);
        using var writer = WriterFactory.OpenWriter(stream, ArchiveType.Zip,
            new WriterOptions(CompressionType.Deflate));
        writer.WriteAll(folder, "*", SearchOption.AllDirectories);
        return dest;
    }

    /// <summary>Extract an archive with the bundled managed engine (no
    /// native compression DLL, which some stripped Windows installs
    /// lack). Entries are bounded, zip-slip is refused, existing
    /// reparse points in the destination are never followed, and
    /// existing files are only overwritten when explicitly allowed.</summary>
    public static int ExtractZipManaged(string zipPath, string destination,
        bool overwrite = true)
    {
        Directory.CreateDirectory(destination);
        string destFull = Path.GetFullPath(destination)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var archive = ArchiveFactory.OpenArchive(zipPath);
        var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
        if (entries.Count > 100_000
            || entries.Sum(e => Math.Max(0, e.Size)) > 20L * 1024 * 1024 * 1024)
            throw new InvalidOperationException(
                "Archive is too large to extract safely.");
        int count = 0;
        foreach (var entry in entries)
        {
            string target = Path.GetFullPath(
                Path.Combine(destination, entry.Key ?? string.Empty));
            if (!target.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                continue; // zip-slip guard
            string parent = Path.GetDirectoryName(target)!;
            string current = destFull.TrimEnd(Path.DirectorySeparatorChar);
            foreach (string part in Path.GetRelativePath(current, parent)
                         .Split(Path.DirectorySeparatorChar,
                             StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == ".") continue;
                current = Path.Combine(current, part);
                if (File.Exists(current) || Directory.Exists(current))
                {
                    if ((File.GetAttributes(current)
                            & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException(
                            "Extraction destination contains a link: " + current);
                }
                else Directory.CreateDirectory(current);
            }
            if ((File.Exists(target) || Directory.Exists(target))
                && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(
                    "Extraction target is a link: " + target);
            entry.WriteToFile(target,
                new ExtractionOptions { Overwrite = overwrite });
            count++;
        }
        return count;
    }

    public static List<string> EmptyFolders(string folder)
    {
        var result = new List<string>();
        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            string[] dirs = Array.Empty<string>();
            try { dirs = Directory.GetDirectories(current); } catch { /* denied */ }
            foreach (var d in dirs)
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) result.Add(d);
                    else stack.Push(d);
                }
                catch { /* denied */ }
            }
        }
        return result;
    }

    public static List<string> SearchByName(string folder, string term, int max = 200)
    {
        var result = new List<string>();
        foreach (var path in SafeEnumerateFiles(folder))
        {
            if (Path.GetFileName(path).Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(path);
                if (result.Count >= max) break;
            }
        }
        return result;
    }

    /// <summary>The exact renames a batch rename would do, so the user
    /// sees them before anything changes.</summary>
    public static List<(string From, string To)> BatchRenamePlan(
        string folder, string prefix)
    {
        GuardUserFolder(folder);
        string safePrefix = string.Concat(prefix.Where(
            c => !Path.GetInvalidFileNameChars().Contains(c)));
        var files = new DirectoryInfo(folder).EnumerateFiles()
            .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0)
            .OrderBy(f => f.Name).ToList();
        var plan = new List<(string, string)>();
        for (int i = 0; i < files.Count; i++)
        {
            string target = Path.Combine(folder,
                $"{safePrefix}_{i + 1:D3}{files[i].Extension}");
            if (string.Equals(target, files[i].FullName,
                    StringComparison.OrdinalIgnoreCase))
                continue;
            if (File.Exists(target)) continue;
            plan.Add((files[i].FullName, target));
        }
        return plan;
    }

    public static int BatchRename(string folder, string prefix)
    {
        var moves = new List<(string, string)>();
        foreach (var (from, to) in BatchRenamePlan(folder, prefix))
        {
            try
            {
                File.Move(from, to);
                moves.Add((from, to));
            }
            catch { /* locked */ }
        }
        WriteJournal(moves);
        return moves.Count;
    }

    /// <summary>Overwrite the file once with random data, flush, then
    /// delete it. Rust core preferred. Links are refused, never
    /// followed, so a shortcut or symlink cannot redirect the wipe to
    /// its target. One overwrite cannot promise anything on SSDs
    /// (wear leveling), shadow copies or cloud-synced folders.</summary>
    public static void SecureDelete(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException(path);
        if (info.LinkTarget != null
            || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException(
                "Refusing to secure-delete a link; pick the real file instead.");
        if (NativeCore.SecureDelete(path)) return;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            byte[] buffer = new byte[64 * 1024];
            long remaining = info.Length;
            while (remaining > 0)
            {
                RandomNumberGenerator.Fill(buffer);
                int chunk = (int)Math.Min(buffer.Length, remaining);
                stream.Write(buffer, 0, chunk);
                remaining -= chunk;
            }
            stream.Flush(flushToDisk: true);
        }
        File.Delete(path);
    }
}
