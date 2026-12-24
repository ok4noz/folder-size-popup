using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;

namespace FolderSizePopup.Services;

public sealed record ChildSizeItem(string Name, long Bytes, bool IsDirectory);

public sealed record FolderScanSnapshot(
    string DisplayTitle,
    string PathSubtitle,
    long TotalBytes,
    long FileCount,
    long FolderCount,
    IReadOnlyList<ChildSizeItem> TopChildren,
    bool IsComplete,
    bool FromCache,
    TimeSpan Elapsed)
{
    public string? Note { get; init; }
    public long? ChildrenTotal { get; init; }
}

public sealed class FolderSizeScanner
{
    private sealed record CacheEntry(FolderScanSnapshot Snapshot, DateTime CachedAtUtc);

    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private static readonly EnumerationOptions SafeEnumOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    private static readonly EnumerationOptions DeepEnumOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = true,
        ReturnSpecialDirectories = false
    };

    public void ClearCache() => _cache.Clear();

    public async Task<FolderScanSnapshot> ScanAsync(
        IReadOnlyList<string> folderPaths,
        bool bypassCache,
        IProgress<FolderScanSnapshot>? progress,
        CancellationToken ct)
    {
        var cacheKey = string.Join("|", folderPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        if (!bypassCache && _cache.TryGetValue(cacheKey, out var cached))
        {
            if (DateTime.UtcNow - cached.CachedAtUtc <= CacheTtl)
            {
                var hit = cached.Snapshot with { FromCache = true };
                progress?.Report(hit);
                return hit;
            }
        }

        var sw = Stopwatch.StartNew();
        bool isMulti = folderPaths.Count > 1;
        string displayTitle = isMulti
            ? $"{folderPaths.Count} folders selected"
            : GetFolderDisplayName(folderPaths[0]);
        string subtitle = isMulti
            ? Path.GetDirectoryName(folderPaths[0]) ?? folderPaths[0]
            : folderPaths[0];

        return await Task.Run(() =>
        {
            long totalBytes = 0;
            long fileCount = 0;
            long folderCount = 0;
            var childSizes = new ConcurrentBag<ChildSizeItem>();
            long lastReportTicks = 0;
            long reportIntervalTicks = TimeSpan.FromMilliseconds(85).Ticks;

            void MaybeReport(bool force = false)
            {
                long now = sw.ElapsedTicks;
                if (!force && now - Interlocked.Read(ref lastReportTicks) < reportIntervalTicks)
                    return;
                Interlocked.Exchange(ref lastReportTicks, now);

                var top = childSizes
                    .OrderByDescending(c => c.Bytes)
                    .Take(5)
                    .ToList();

                progress?.Report(new FolderScanSnapshot(
                    displayTitle,
                    subtitle,
                    Interlocked.Read(ref totalBytes),
                    Interlocked.Read(ref fileCount),
                    Interlocked.Read(ref folderCount),
                    top,
                    IsComplete: false,
                    FromCache: false,
                    Elapsed: sw.Elapsed));
            }

            MaybeReport(force: true);

            if (isMulti)
            {
                var parallelOpts = new ParallelOptions
                {
                    CancellationToken = ct,
                    MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount)
                };

                Parallel.ForEach(folderPaths, parallelOpts, path =>
                {
                    ct.ThrowIfCancellationRequested();
                    var (bytes, files, dirs) = ScanDirectoryDeep(path, ct, (b, f, d) =>
                    {
                        Interlocked.Add(ref totalBytes, b);
                        Interlocked.Add(ref fileCount, f);
                        Interlocked.Add(ref folderCount, d);
                        MaybeReport();
                    });
                    childSizes.Add(new ChildSizeItem(GetFolderDisplayName(path), bytes, true));
                    MaybeReport();
                });
            }
            else
            {
                string rootPath = folderPaths[0];
                var rootDir = new DirectoryInfo(rootPath);
                var subDirs = new List<DirectoryInfo>();

                try
                {
                    foreach (var entry in rootDir.EnumerateFileSystemInfos("*", SafeEnumOptions))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (entry is FileInfo fi)
                        {
                            long len = 0;
                            try { len = fi.Length; } catch { }
                            Interlocked.Add(ref totalBytes, len);
                            Interlocked.Increment(ref fileCount);
                            childSizes.Add(new ChildSizeItem(fi.Name, len, false));
                        }
                        else if (entry is DirectoryInfo di)
                        {
                            Interlocked.Increment(ref folderCount);
                            subDirs.Add(di);
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }

                MaybeReport(force: true);

                var parallelOpts = new ParallelOptions
                {
                    CancellationToken = ct,
                    MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount)
                };

                Parallel.ForEach(subDirs, parallelOpts, subDir =>
                {
                    ct.ThrowIfCancellationRequested();
                    var (bytes, files, dirs) = ScanDirectoryDeep(subDir.FullName, ct, (b, f, d) =>
                    {
                        Interlocked.Add(ref totalBytes, b);
                        Interlocked.Add(ref fileCount, f);
                        Interlocked.Add(ref folderCount, d);
                        MaybeReport();
                    });
                    childSizes.Add(new ChildSizeItem(subDir.Name, bytes, true));
                    MaybeReport();
                });
            }

            ct.ThrowIfCancellationRequested();
            sw.Stop();

            var finalTop = childSizes
                .Where(c => c.Bytes > 0)
                .OrderByDescending(c => c.Bytes)
                .Take(5)
                .ToList();

            var finalSnapshot = new FolderScanSnapshot(
                displayTitle,
                subtitle,
                Interlocked.Read(ref totalBytes),
                Interlocked.Read(ref fileCount),
                Interlocked.Read(ref folderCount),
                finalTop,
                IsComplete: true,
                FromCache: false,
                Elapsed: sw.Elapsed);

            _cache[cacheKey] = new CacheEntry(finalSnapshot, DateTime.UtcNow);
            progress?.Report(finalSnapshot);
            return finalSnapshot;
        }, ct);
    }

    private static (long Bytes, long Files, long Dirs) ScanDirectoryDeep(
        string dirPath,
        CancellationToken ct,
        Action<long, long, long> onBatch)
    {
        long localBytes = 0;
        long localFiles = 0;
        long localDirs = 0;
        long batchBytes = 0;
        long batchFiles = 0;
        long batchDirs = 0;

        try
        {
            var dirInfo = new DirectoryInfo(dirPath);
            foreach (var entry in dirInfo.EnumerateFileSystemInfos("*", DeepEnumOptions))
            {
                ct.ThrowIfCancellationRequested();
                if (entry is FileInfo fi)
                {
                    long len = 0;
                    try { len = fi.Length; } catch { }
                    localBytes += len;
                    localFiles++;
                    batchBytes += len;
                    batchFiles++;
                }
                else if (entry is DirectoryInfo)
                {
                    localDirs++;
                    batchDirs++;
                }

                if ((batchFiles + batchDirs) >= 256)
                {
                    onBatch(batchBytes, batchFiles, batchDirs);
                    batchBytes = 0;
                    batchFiles = 0;
                    batchDirs = 0;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        if (batchBytes > 0 || batchFiles > 0 || batchDirs > 0)
        {
            onBatch(batchBytes, batchFiles, batchDirs);
        }

        return (localBytes, localFiles, localDirs);
    }

    private static string GetFolderDisplayName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        double value = bytes;
        var en = System.Globalization.CultureInfo.InvariantCulture;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024.0;
            unit++;
        }

        return unit == 0
            ? $"{value.ToString("0", en)} {units[unit]}"
            : value >= 100
                ? $"{value.ToString("0.#", en)} {units[unit]}"
                : $"{value.ToString("0.##", en)} {units[unit]}";
    }
}
