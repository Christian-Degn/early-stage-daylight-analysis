using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Store;

namespace QuickDaylight.Revit.Model;

/// <summary>Host Rooms and geometry in ARK mode, or host Spaces and linked geometry in VENT mode.</summary>
internal sealed class AnalysisSource(Document host, LinkedModel? link)
{
    private readonly ResultStore? _local = link is null ? LocalStore.For(host) : null;

    public Document Host => host;
    public LinkedModel? Link => link;
    public bool IsArk => link is null;
    public Document Geometry { get; } = link?.Document ?? host;
    public Transform Transform { get; } = link?.Transform ?? Transform.Identity;
    public Phase? Phase { get; } = link is null ? HostPhase(host) : link.Phase;
    public string Name => Geometry.Title;
    public string ZoneName => IsArk ? "Room" : "Space";
    public string ZoneNames => IsArk ? "Rooms" : "Spaces";
    public double NorthAngle => link?.NorthAngleDegrees() ?? Extractor.NorthAngle(host);

    private static Phase? HostPhase(Document host) =>
        host.ActiveView?.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId() is { } phaseId &&
        host.GetElement(phaseId) is Phase activePhase
            ? activePhase
            : host.Phases.Size > 0 ? host.Phases.get_Item(host.Phases.Size - 1) : null;

    public Room? RoomAt(XYZ point) =>
        Phase is { } phase ? Geometry.GetRoomAtPoint(point, phase) : Geometry.GetRoomAtPoint(point);

    public IReadOnlyList<ContextLink> LoadedContextLinks() => ContextLink.Loaded(host, link)
        .OrderBy(context => context.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(context => context.Id, StringComparer.Ordinal).ToList();

    public ContextSelection LoadContextSelection() => LocalStore.For(host).LoadSettings<ContextSelection>("context");

    public void SaveContextSelection(ContextSelection selection) => LocalStore.For(host).SaveSettings("context", selection);

    public OverrideSet LoadOverrides() =>
        _local?.LoadSettings<OverrideSet>("overrides") ?? ProjectSettings.Load(host).Overrides;

    public OverrideSet UpdateOverrides(Func<OverrideSet, OverrideSet> update, string description)
    {
        if (_local is not null)
        {
            var overrides = update(_local.LoadSettings<OverrideSet>("overrides"));
            _local.SaveSettings("overrides", overrides);
            return overrides;
        }

        using var transaction = new Transaction(host, $"Early Stage Daylight: {description}");
        transaction.Start();
        var settings = ProjectSettings.Load(host);
        var changed = update(settings.Overrides);
        (settings with { Overrides = changed }).Save(host);
        transaction.Commit();
        return changed;
    }

    public Dictionary<string, ZoneSettings> LoadRoomSettings() =>
        _local?.LoadSettings<Dictionary<string, ZoneSettings>>("rooms") ?? [];

    public void SaveRoomSettings(IEnumerable<ExtractedSpace> rooms, Func<ZoneSettings, ZoneSettings> update)
    {
        var store = _local ?? throw new InvalidOperationException("Room settings are only available in ARK mode.");
        var settings = LoadRoomSettings();
        foreach (var room in rooms)
        {
            settings[room.Space.UniqueId] = update(room.Settings);
        }

        store.SaveSettings("rooms", settings);
    }
}

internal sealed record ZoneSettings(SpaceUsage Usage = SpaceUsage.Bolig, bool Excluded = false, string? Glass = null, string? MergeGroup = null)
{
    public static ZoneSettings FromSpace(SpatialElement space)
    {
        var group = SpaceParameters.GetText(space, ParameterSchema.MergeGroup);
        return new ZoneSettings(
            SpaceParameters.GetUsage(space),
            SpaceParameters.GetYesNo(space, ParameterSchema.Exclude),
            SpaceParameters.GetText(space, ParameterSchema.GlassOverride),
            string.IsNullOrWhiteSpace(group) ? null : group);
    }
}
