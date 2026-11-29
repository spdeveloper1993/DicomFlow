namespace DicomFlow.Services;

/// <summary>Copies CD/DVD contents into a local temporary cache folder and cleans it up afterwards.</summary>
public static class CacheService
{
    public record CopyResult(int Copied, int Failed, long Bytes);

    public static Task<CopyResult> CopyToCacheAsync(string source, string destination,
        IProgress<(int Percent, string Message)>? progress, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            progress?.Report((0, "Reading disc contents..."));

            var files = Directory.EnumerateFiles(source, "*", options)
                .Where(f => !DicomUtil.ShouldSkip(f))
                .Select(f => new FileInfo(f))
                .ToList();
            long total = files.Sum(f => f.Length);

            var root = Path.GetPathRoot(Path.GetFullPath(destination));
            if (!string.IsNullOrEmpty(root))
            {
                var free = new DriveInfo(root).AvailableFreeSpace;
                if (free < total + 100L * 1024 * 1024)
                    throw new IOException(
                        $"Not enough free disk space for the cache ({total / 1048576} MB needed, {free / 1048576} MB free).");
            }

            Directory.CreateDirectory(destination);
            AppLog.Info($"Copying {files.Count} files ({total / 1048576.0:F1} MB) from '{source}' to cache '{destination}'.");

            int copied = 0, failed = 0;
            long done = 0;
            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var target = Path.Combine(destination, Path.GetRelativePath(source, f.FullName));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(f.FullName, target, overwrite: true);
                    File.SetAttributes(target, FileAttributes.Normal); // CD files are read-only
                    copied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    AppLog.Error($"Could not copy '{f.FullName}': {ex.Message}");
                }

                done += f.Length;
                int pct = total == 0 ? 100 : (int)(done * 100 / total);
                progress?.Report((pct, $"Copying disc to cache... {copied + failed}/{files.Count} files ({pct}%)"));
            }

            AppLog.Info($"Cache copy finished: {copied} copied, {failed} failed.");
            return new CopyResult(copied, failed, done);
        }, ct);
    }

    public static bool DeleteCache(string dir) => DeleteCache(dir, quiet: false);

    /// <summary>
    /// Deletes a temporary folder. A file that is still being closed (virus scanner, Windows Search, a COM component)
    /// is retried for a few seconds before giving up; leftovers are removed by <see cref="CleanupStaleWorkFolders"/>.
    /// </summary>
    public static bool DeleteCache(string dir, bool quiet)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            try
            {
                if (!Directory.Exists(dir)) return true;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir, recursive: true);
                if (!quiet) AppLog.Info($"Deleted temporary cache '{dir}'.");
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                if (attempt == 2) { GC.Collect(); GC.WaitForPendingFinalizers(); } // release handles held by finalizable objects
                Thread.Sleep(250 + attempt * 100);
            }
            catch (Exception ex)
            {
                last = ex;
                break;
            }
        }
        if (!quiet)
            AppLog.Warn($"Temporary folder '{dir}' could not be deleted yet ({last?.Message}); it will be removed the next time Dicom Flow starts.");
        return false;
    }

    /// <summary>
    /// Removes temporary work folders of DICOM Transfer, Burn and Download that a previous session could not delete
    /// (older than <paramref name="minAge"/>, so work of another running Dicom Flow window is not touched).
    /// </summary>
    public static int CleanupStaleWorkFolders(TimeSpan minAge)
    {
        int removed = 0;
        foreach (var name in new[] { "Transfer", "Burn", "Download" })
        {
            var root = Path.Combine(DicomFlow.Models.AppSettings.DataDir, name);
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
            {
                try
                {
                    if (DateTime.Now - Directory.GetLastWriteTime(dir) < minAge) continue;
                    if (DeleteCache(dir, quiet: true)) removed++;
                }
                catch
                {
                    // ignore
                }
            }
        }
        if (removed > 0) AppLog.Info($"Removed {removed} temporary folder(s) left over from an earlier session.");
        return removed;
    }

    public static long GetSize(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length)
                : 0;
        }
        catch
        {
            return 0;
        }
    }
}
