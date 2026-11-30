using System.Diagnostics;
using System.Text;

namespace QuickDaylight.Radiance;

/// <summary>A located Radiance installation and a helper to run its programs.</summary>
public sealed class RadianceInstall
{
    public RadianceInstall(string root)
    {
        Root = root;
        BinDir = Path.Combine(root, "bin");
        LibDir = Path.Combine(root, "lib");
        if (!File.Exists(Exe("rcontrib")))
        {
            throw new DirectoryNotFoundException($"Radiance not found in {root} (missing bin/rcontrib.exe).");
        }
    }

    public string Root { get; }

    public string BinDir { get; }

    public string LibDir { get; }

    /// <summary>Finds Radiance via <see cref="RadianceLocator"/>; throws with a helpful message if missing.</summary>
    public static RadianceInstall Find() =>
        new(RadianceLocator.Find() ?? throw new DirectoryNotFoundException(
            "Radiance binaries not found. Run tools/fetch-binaries.ps1 or set " + RadianceLocator.EnvironmentVariable + "."));

    public string Exe(string program) => Path.Combine(BinDir, program + ".exe");

    /// <summary>Runs a Radiance program and returns its stdout bytes. Throws on a non-zero exit code.</summary>
    public async Task<byte[]> RunAsync(
        string program,
        IEnumerable<string> args,
        string workingDirectory,
        byte[]? stdin = null,
        CancellationToken cancellationToken = default)
    {
        var (stdout, _) = await RunExecutableAsync(Exe(program), LibDir, args, workingDirectory, stdin, cancellationToken)
            .ConfigureAwait(false);
        return stdout;
    }

    internal static async Task<(byte[] Stdout, string Stderr)> RunExecutableAsync(
        string executable,
        string libraryDirectory,
        IEnumerable<string> args,
        string workingDirectory,
        byte[]? stdin,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        // RAYPATH: current folder first, then Radiance's lib (cal files such as reinhart.cal, rayinit.cal).
        psi.Environment["RAYPATH"] = "." + Path.PathSeparator + libraryDirectory;

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
        });

        var stdoutTask = ReadAllAsync(process.StandardOutput.BaseStream);
        var stderrTask = process.StandardError.ReadToEndAsync();

        IOException? inputError = null;
        try
        {
            if (stdin is not null)
            {
                await process.StandardInput.BaseStream.WriteAsync(stdin, cancellationToken).ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (IOException ex)
        {
            // The child may have rejected the command before reading stdin. Prefer its diagnostic.
            inputError = ex;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            throw new RadianceException(Path.GetFileNameWithoutExtension(executable), process.ExitCode, stderr);
        }

        if (inputError is not null)
        {
            throw inputError;
        }

        return (stdout, stderr);
    }

    /// <summary>Runs a program and writes its stdout to <paramref name="outputPath"/>.</summary>
    public async Task RunToFileAsync(string program, IEnumerable<string> args, string workingDirectory, string outputPath, CancellationToken cancellationToken = default)
    {
        var bytes = await RunAsync(program, args, workingDirectory, null, cancellationToken).ConfigureAwait(false);
        await File.WriteAllBytesAsync(outputPath, bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Version string reported by rcontrib (e.g. "RADIANCE 6.1a 2026-11-20 LBNL (...)").</summary>
    public async Task<string> VersionAsync()
    {
        var bytes = await RunAsync("rcontrib", ["-version"], LibDir).ConfigureAwait(false);
        return Encoding.ASCII.GetString(bytes).Trim();
    }

    /// <summary>Splits a parameter string such as "-ab 2 -ad 1024" into arguments.</summary>
    public static string[] SplitArgs(string parameters) =>
        parameters.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static async Task<byte[]> ReadAllAsync(Stream s)
    {
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms).ConfigureAwait(false);
        return ms.ToArray();
    }
}

public sealed class RadianceException(string program, int exitCode, string stderr)
    : Exception($"{program} failed with exit code {exitCode}: {stderr.Trim()}")
{
    public string Program { get; } = program;

    public int ExitCode { get; } = exitCode;

    public string StandardError { get; } = stderr;
}
