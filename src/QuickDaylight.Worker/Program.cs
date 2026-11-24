using QuickDaylight.Core;
using QuickDaylight.Radiance;

// Out-of-process worker. Phase 0 skeleton: argument parsing only.
// Phase 1 adds: QuickDaylight.Worker --job shoebox.json

if (args.Length == 2 && args[0] == "--job")
{
    Console.Error.WriteLine($"Job runner not implemented yet (phase 1). Job file: {args[1]}");
    return 2;
}

Console.WriteLine("QuickDaylight.Worker");
Console.WriteLine(Disclaimer.Text);
Console.WriteLine($"Radiance: {RadianceLocator.Find() ?? "not found (run tools/fetch-binaries.ps1)"}");
Console.WriteLine("Usage: QuickDaylight.Worker --job <job.json>");
return args.Length == 0 ? 0 : 1;
