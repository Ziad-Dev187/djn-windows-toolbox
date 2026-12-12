using System.IO;
using SharpCompress.Archives;
using SharpCompress.Writers;
using SharpCompress.Common;
using System.Security.Cryptography;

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

    public static Dictionary<string, List<FileInfo>> OrganizePlan(string folder)
    {
        var plan = new Dictionary<string, List<FileInfo>>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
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
        int moved = 0;
        foreach (var (category, files) in plan)
        {
            string dest = Path.Combine(folder, category);
            Directory.CreateDirectory(dest);
            foreach (var file in files)
            {
                string target = Path.Combine(dest, file.Name);
                if (File.Exists(target))
                    target = Path.Combine(dest, $"{file.Name[..^file.Extension.Length]}_{DateTime.Now:HHmmss}{file.Extension}");
                try { File.Move(file.FullName, target); moved++; } catch { /* locked */ }
            }
        }
        return moved;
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

    /// <summary>Extract a zip with the bundled managed engine (no native
    /// compression DLL, which some stripped Windows installs lack).</summary>
    public static void ExtractZipManaged(string zipPath, string destination)
    {
        Directory.CreateDirectory(destination);
        string destFull = Path.GetFullPath(destination)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var archive = ArchiveFactory.OpenArchive(zipPath);
        foreach (var entry in archive.Entries.Where(e => !e.IsDirectory))
        {
            string target = Path.GetFullPath(
                Path.Combine(destination, entry.Key ?? string.Empty));
            if (!target.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                continue; // zip-slip guard
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.WriteToFile(target, new ExtractionOptions { Overwrite = true });
        }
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

    public static int BatchRename(string folder, string prefix)
    {
        // Prefix is validated by the caller; still strip path characters defensively.
        string safePrefix = string.Concat(prefix.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        var files = new DirectoryInfo(folder).EnumerateFiles().OrderBy(f => f.Name).ToList();
        int renamed = 0;
        for (int i = 0; i < files.Count; i++)
        {
            string target = Path.Combine(folder, $"{safePrefix}_{i + 1:D3}{files[i].Extension}");
            if (string.Equals(target, files[i].FullName, StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(target)) continue;
            try { File.Move(files[i].FullName, target); renamed++; } catch { /* locked */ }
        }
        return renamed;
    }

    /// <summary>Overwrite with random data, flush, then delete. Rust core preferred.</summary>
    public static void SecureDelete(string path)
    {
        if (NativeCore.SecureDelete(path)) return;
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException(path);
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
