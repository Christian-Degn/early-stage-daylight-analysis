using QuickDaylight.Radiance;

namespace QuickDaylight.Radiance.Tests;

public class RunStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "qd-runstore-" + Guid.NewGuid().ToString("N"));

    public RunStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string Run(string name)
    {
        var d = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(d, "scene"));
        File.WriteAllText(Path.Combine(d, "scene", "geometry.rad"), new string('x', 1000));
        File.WriteAllText(Path.Combine(d, "job.json"), "{}");
        File.WriteAllText(Path.Combine(d, "results.json"), "{}");
        return d;
    }

    [Fact]
    public void Working_files_are_removed_and_results_kept()
    {
        var d = Run("20261126-100000-aaaaaa");
        RunStore.RemoveWorkingFiles(d);
        Assert.False(Directory.Exists(Path.Combine(d, "scene")));
        Assert.False(File.Exists(Path.Combine(d, "job.json")));
        Assert.True(File.Exists(Path.Combine(d, "results.json")));
    }

    [Fact]
    public void Prune_keeps_the_newest_and_protected_folders()
    {
        var names = Enumerable.Range(0, 6).Select(i => $"20261126-10000{i}-aaaaaa").ToList();
        names.ForEach(n => Run(n));
        var deleted = RunStore.Prune(_root, keep: 3, protect: [Path.Combine(_root, names[0])]);
        Assert.Equal(2, deleted);
        var left = Directory.GetDirectories(_root).Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.Equal([names[0], names[3], names[4], names[5]], left);
        Assert.All(left, n => Assert.False(Directory.Exists(Path.Combine(_root, n!, "scene"))));
    }

    [Fact]
    public void Prune_of_missing_folder_does_nothing() => Assert.Equal(0, RunStore.Prune(Path.Combine(_root, "none")));
}
