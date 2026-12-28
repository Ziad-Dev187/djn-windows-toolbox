using System.IO;

namespace DjnToolbox.Services;

/// <summary>Bounded disk-usage scan for the visual map. Reparse points are
/// never followed, inaccessible folders are skipped, and the scan stops
/// at fixed entry/depth limits instead of walking a drive forever.</summary>
public static class DiskMap
{
    public sealed record Entry(string Path, string Name, long Bytes, bool IsFolder);
    public sealed record Result(
        string Root, List<Entry> Entries, long TotalBytes,
        int Visited, bool Partial);

    private const int MaxVisited = 250000;
    private const int MaxDepth = 12;
    private const int MaxShown = 80;

    public static Result Scan(
        string root, CancellationToken token,
        Action<int, long>? progress = null)
    {
        string fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
            throw new DirectoryNotFoundException(fullRoot);
        if ((File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException(L.T(
                "المجلد المختار رابط مختصر، فمش هنفحصه.",
                "The chosen folder is a reparse point, so it will not be scanned."));

        int visited = 0;
        bool partial = false;
        var entries = new List<Entry>();

        long FolderSize(string folder, int depth)
        {
            long total = 0;
            string[] files = Array.Empty<string>(), dirs = Array.Empty<string>();
            try { files = Directory.GetFiles(folder); } catch { partial = true; }
            try { dirs = Directory.GetDirectories(folder); } catch { partial = true; }
            foreach (string file in files)
            {
                token.ThrowIfCancellationRequested();
                if (++visited > MaxVisited) { partial = true; return total; }
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                        total += new FileInfo(file).Length;
                }
                catch { partial = true; }
                if (visited % 2000 == 0) progress?.Invoke(visited, total);
            }
            foreach (string dir in dirs)
            {
                token.ThrowIfCancellationRequested();
                if (++visited > MaxVisited) { partial = true; return total; }
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                        continue;
                }
                catch { partial = true; continue; }
                if (depth >= MaxDepth) { partial = true; continue; }
                total += FolderSize(dir, depth + 1);
            }
            return total;
        }

        string[] topFiles = Array.Empty<string>(), topDirs = Array.Empty<string>();
        try { topFiles = Directory.GetFiles(fullRoot); } catch { partial = true; }
        try { topDirs = Directory.GetDirectories(fullRoot); } catch { partial = true; }

        foreach (string dir in topDirs)
        {
            token.ThrowIfCancellationRequested();
            if (++visited > MaxVisited) { partial = true; break; }
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                    continue;
            }
            catch { partial = true; continue; }
            long bytes = FolderSize(dir, 1);
            entries.Add(new Entry(dir, Path.GetFileName(dir), bytes, true));
            progress?.Invoke(visited, entries.Sum(e => e.Bytes));
            if (visited > MaxVisited) break;
        }
        foreach (string file in topFiles)
        {
            token.ThrowIfCancellationRequested();
            if (++visited > MaxVisited) { partial = true; break; }
            try
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    continue;
                entries.Add(new Entry(
                    file, Path.GetFileName(file), new FileInfo(file).Length, false));
            }
            catch { partial = true; }
        }

        long totalBytes = entries.Sum(e => e.Bytes);
        var shown = entries.OrderByDescending(e => e.Bytes).Take(MaxShown).ToList();
        if (entries.Count > shown.Count) partial = true;
        return new Result(fullRoot, shown, totalBytes, visited, partial);
    }
}
