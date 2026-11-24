using QuickDaylight.Core.Analysis;

namespace QuickDaylight.Radiance;

/// <summary>Request for daylight coefficients from sensor points to sky patches.</summary>
/// <param name="SceneFolder">Folder with the scene files written by <see cref="SceneWriter"/>.</param>
/// <param name="Points">Upward-facing sensor points.</param>
/// <param name="Parameters">Radiance ambient parameters, e.g. "-ab 2 -ad 1024 -lw 1e-3".</param>
public sealed record DaylightCoefficientRequest(
    string SceneFolder,
    IReadOnlyList<SensorPoint> Points,
    string Parameters);

/// <summary>
/// A backend that computes daylight coefficients. Implementations: Radiance CPU (always available),
/// Accelerad GPU (phase 5), and later a predictor.
/// </summary>
public interface IRayEngine
{
    /// <summary>Short name written to results, e.g. "CPU" or "GPU".</summary>
    string Name { get; }

    /// <summary>
    /// Returns daylight coefficients, row-major [points × <see cref="SkyMatrix.Mf1Patches"/>], one value per patch
    /// (grey scenes: the mean of the RGB channels).
    /// </summary>
    Task<float[]> ComputeDaylightCoefficientsAsync(
        DaylightCoefficientRequest request,
        IProgress<int>? pointsDone = null,
        CancellationToken cancellationToken = default);
}
