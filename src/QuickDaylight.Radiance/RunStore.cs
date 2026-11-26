namespace QuickDaylight.Radiance;

/// <summary>
/// Keeps the run folders small: after a run only results.json (and report.txt) are needed; the scene, the sky files
/// and the copy of the job are deleted. Old run folders beyond a limit are removed.
/// </summary>
public static class RunStore
{
    /// <summary>Run folders kept by <see cref="Prune"/>.</summary>
    public const int DefaultKeep = 20;

    /// <summary>Folders and files in a run folder that are only needed while the run is calculating.</summary>
    private static readonly string[] WorkingDirectories = ["scene", "sky"];
    private static readonly string[] WorkingFiles = ["job.json"];

    /// <summary>Deletes the working files of one run folder. Errors are ignored (a file may be open).</summary>
    public static void RemoveWorkingFiles(string runFolder)
    {
        foreach (var d in WorkingDirectories)
        {
            TryDelete(Path.Combine(runFolder, d), directory: true);
        }

        foreach (var f in WorkingFiles)
        {
            TryDelete(Path.Combine(runFolder, f), directory: false);
        }
    }

    /// <summary>
    /// Keeps the newest <paramref name="keep"/> sub-folders of <paramref name="root"/> (by name, which starts with the
    /// run time), deletes the rest, and removes working files left in the kept ones by older versions.
    /// Folders listed in <paramref name="protect"/> are never deleted.
    /// </summary>
    /// <returns>Number of folders deleted.</returns>
    public static int Prune(string root, int keep = DefaultKeep, IEnumerable<string>? protect = null, bool removeWorkingFiles = true)
    {
        if (!Directory.Exists(root))
        {
            return 0;
        }

        var protectedSet = new HashSet<string>((protect ?? []).Where(p => !string.IsNullOrEmpty(p)).Select(Normalize), StringComparer.OrdinalIgnoreCase);
        var folders = Directory.GetDirectories(root).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList();
        var deleted = 0;
        for (var i = 0; i < folders.Count; i++)
        {
            if (i < keep || protectedSet.Contains(Normalize(folders[i])))
            {
                if (removeWorkingFiles)
                {
                    RemoveWorkingFiles(folders[i]);
                }

                continue;
            }

            if (TryDelete(folders[i], directory: true))
            {
                deleted++;
            }
        }

        return deleted;
    }

    /// <summary>Deletes files in a folder older than <paramref name="maxAge"/> (e.g. leftover job inputs).</summary>
    public static int DeleteOldFiles(string folder, TimeSpan maxAge)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var deleted = 0;
        foreach (var f in Directory.GetFiles(folder))
        {
            if (DateTime.Now - File.GetLastWriteTime(f) > maxAge && TryDelete(f, directory: false))
            {
                deleted++;
            }
        }

        return deleted;
    }

    /// <summary>Total size of a folder in bytes.</summary>
    public static long Size(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;

    private static string Normalize(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);

    private static bool TryDelete(string path, bool directory)
    {
        try
        {
            if (directory && Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
                return true;
            }

            if (!directory && File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In use or read-only: try again next time.
        }

        return false;
    }
}
