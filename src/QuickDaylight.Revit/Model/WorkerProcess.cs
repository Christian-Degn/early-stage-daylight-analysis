using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using QuickDaylight.Core.Jobs;
using QuickDaylight.Radiance;

namespace QuickDaylight.Revit.Model;

/// <summary>
/// Runs one job in the out-of-process Worker and reports its JSON-lines progress. No Revit API: safe to await
/// from a window while Revit stays responsive.
/// </summary>
internal sealed class WorkerProcess
{
    private readonly StringBuilder _stderr = new();
    private Process? _process;
    private string? _runFolder;
    private string? _error;
    private volatile bool _cancelled;

    /// <summary>Progress as (fraction 0..1, text), on the Worker's output thread.</summary>
    public event Action<double, string>? Progress;

    public bool Cancelled => _cancelled;

    /// <summary>Removes old run folders, diagnostics and stale job inputs (keeps %LOCALAPPDATA%\QuickDaylight small).</summary>
    public static void Cleanup(string? keepRunFolder)
    {
        var jobs = Path.Combine(RunOptions.DefaultRoot, "jobs");
        RunStore.Prune(Path.Combine(RunOptions.DefaultRoot, "runs"), RunStore.DefaultKeep, keepRunFolder is null ? null : [keepRunFolder]);
        RunStore.Prune(Path.Combine(RunOptions.DefaultRoot, "diagnostics"), 10, removeWorkingFiles: false);
        if (Directory.Exists(jobs))
        {
            RunStore.DeleteOldFiles(jobs, TimeSpan.FromHours(1));
        }
    }

    /// <summary>Runs the job; returns the run folder (with results.json). Throws <see cref="WorkerException"/> on failure.</summary>
    public async Task<string> RunAsync(JobDefinition job, int spaceCount)
    {
        var jobsFolder = Path.Combine(RunOptions.DefaultRoot, "jobs");
        Directory.CreateDirectory(jobsFolder);
        var jobPath = Path.Combine(jobsFolder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
        await File.WriteAllTextAsync(jobPath, JsonSerializer.Serialize(job, Json.Options)).ConfigureAwait(false);

        var psi = new ProcessStartInfo(AddinPaths.WorkerExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("--job");
        psi.ArgumentList.Add(jobPath);

        try
        {
            using var process = new Process { StartInfo = psi };
            process.OutputDataReceived += (_, e) => OnLine(e.Data, spaceCount);
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (_stderr)
                    {
                        _stderr.AppendLine(e.Data);
                    }
                }
            };
            process.Start();
            _process = process;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync().ConfigureAwait(false);
            if (_cancelled)
            {
                throw new WorkerException("The analysis was cancelled.", cancelled: true);
            }

            if (_error is not null || _runFolder is null)
            {
                throw new WorkerException(_error ?? $"The Worker stopped (exit code {process.ExitCode}). {_stderr.ToString().Trim()}");
            }

            return _runFolder;
        }
        finally
        {
            _process = null;
            try
            {
                File.Delete(jobPath); // the run folder has what is needed
            }
            catch (IOException)
            {
            }
        }
    }

    public void Cancel()
    {
        _cancelled = true;
        try
        {
            _process?.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
    }

    private void OnLine(string? line, int spaceCount)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '{')
        {
            return;
        }

        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "progress":
                    var stage = root.GetProperty("stage").GetString() ?? "";
                    var fraction = root.GetProperty("fraction").GetDouble();
                    var (from, to, text) = stage switch
                    {
                        "weather" => (0.00, 0.03, "Reading the weather file"),
                        "sky" => (0.03, 0.08, "Sky matrix"),
                        "scene" => (0.08, 0.12, "Building the Radiance scene"),
                        "engine" => (0.12, 0.15, "Checking GPU"),
                        "rcontrib" => (0.15, 0.95, "Tracing daylight"),
                        "metrics" => (0.95, 0.99, "Calculating sDA"),
                        _ => (1.0, 1.0, "Finishing"),
                    };
                    var detail = root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                        ? message.GetString()
                        : null;
                    Progress?.Invoke(from + ((to - from) * fraction), string.IsNullOrWhiteSpace(detail)
                        ? $"{text}…  ({spaceCount} Spaces)"
                        : $"{text}…  {detail}");
                    break;
                case "result":
                    _runFolder = root.GetProperty("runFolder").GetString();
                    break;
                case "error":
                    _error = root.GetProperty("message").GetString();
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Not a progress line we understand; ignore.
        }
    }
}

internal sealed class WorkerException(string message, bool cancelled = false) : Exception(message)
{
    public bool Cancelled { get; } = cancelled;
}
