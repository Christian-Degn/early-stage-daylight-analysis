namespace QuickDaylight.Core.Materials;

/// <summary>A rectangular glazing correction attached to one solid in a linked window.</summary>
public sealed record GlazingPanelOverride(
    string LinkId, string FamilyTypeId, string FamilyType, string? WindowId, long WindowElementId,
    string PanelKey, string PanelLabel, string? GlassTypeId)
{
    public const string FollowWindowLabel = "Follow window glass type";

    public bool MatchesWindow(string windowId) => WindowId is null || WindowId == windowId;

    public bool SameTarget(GlazingPanelOverride other) => LinkId == other.LinkId && FamilyTypeId == other.FamilyTypeId
        && WindowId == other.WindowId && PanelKey == other.PanelKey;

    public string ScopeLabel => WindowId is null ? "Matching panel across family type" : $"Window {WindowElementId}";
}

/// <summary>One saved correction and the number of windows to which it was applied during extraction.</summary>
public sealed record GlazingPanelUse(string FamilyType, string Panel, string Scope, string? GlassTypeId, string GlassType, double? Lt, int Windows);
