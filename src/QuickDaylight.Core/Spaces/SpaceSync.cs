using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Core.Spaces;

/// <summary>A placed room in the linked model, in host coordinates (metres).</summary>
/// <param name="Location">The room's location point in plan.</param>
/// <param name="Floor">Outer boundary, if known; used to test whether a Space lies in the room.</param>
public sealed record RoomInfo(
    string UniqueId,
    string Number,
    string Name,
    double LevelElevation,
    Point2 Location,
    double Area,
    Polygon2? Floor = null);

/// <summary>An MEP Space in the host model (metres).</summary>
public sealed record SpaceInfo(
    long Id,
    string? LinkedRoomUid,
    string Number,
    string Name,
    double LevelElevation,
    Point2 Location,
    double Area);

public enum SyncActionKind
{
    /// <summary>No Space for this room yet: create one.</summary>
    Create,

    /// <summary>Space matched by UniqueId; update the listed properties.</summary>
    Update,

    /// <summary>Space matched by UniqueId and nothing changed.</summary>
    Unchanged,

    /// <summary>Space without a (valid) UniqueId matched by position, area and number: store the UniqueId.</summary>
    Adopt,

    /// <summary>Several Spaces could belong to this room: leave them and tell the user.</summary>
    Ambiguous,

    /// <summary>The Space's room is no longer in the linked model. The Space is kept (it holds settings).</summary>
    Orphan,
}

/// <summary>One step of a sync. <see cref="Room"/> is null for <see cref="SyncActionKind.Orphan"/>, <see cref="Space"/> for <see cref="SyncActionKind.Create"/>.</summary>
public sealed record SyncAction(SyncActionKind Kind, RoomInfo? Room, SpaceInfo? Space, IReadOnlyList<string> Changes)
{
    public IReadOnlyList<SpaceInfo> Candidates { get; init; } = [];
}

public sealed record SyncTolerances
{
    /// <summary>A Space whose location is further than this from the room's location is moved (metres).</summary>
    public double Move { get; init; } = 0.10;

    /// <summary>Level elevations closer than this count as the same level (metres).</summary>
    public double Level { get; init; } = 0.10;

    /// <summary>Fallback match for rooms without an outline: relative area difference allowed.</summary>
    public double AreaRelative { get; init; } = 0.10;

    /// <summary>Fallback match without a floor outline: max distance between location points (metres).</summary>
    public double FallbackDistance { get; init; } = 1.0;
}

/// <summary>
/// Decides how MEP Spaces follow the rooms of the linked model (brief section 4):
/// match on the stored room UniqueId first, then fall back to position + area + number.
/// </summary>
public static class SpaceSyncPlanner
{
    public static List<SyncAction> Plan(IReadOnlyList<RoomInfo> rooms, IReadOnlyList<SpaceInfo> spaces, SyncTolerances? tolerances = null)
    {
        var tol = tolerances ?? new SyncTolerances();
        var actions = new List<SyncAction>();
        var roomByUid = rooms.ToDictionary(r => r.UniqueId, StringComparer.Ordinal);
        var used = new HashSet<long>();

        // 1. UniqueId matches. If two Spaces claim the same room, the first (lowest id) wins; the rest go to the fallback.
        var matchedRooms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var space in spaces.OrderBy(s => s.Id))
        {
            if (space.LinkedRoomUid is { Length: > 0 } uid && roomByUid.TryGetValue(uid, out var room) && matchedRooms.Add(uid))
            {
                used.Add(space.Id);
                var changes = Changes(room, space, tol);
                actions.Add(new SyncAction(changes.Count == 0 ? SyncActionKind.Unchanged : SyncActionKind.Update, room, space, changes));
            }
        }

        // 2. Fallback for rooms without a Space: free Spaces (no UniqueId, or one that no longer exists, or a duplicate)
        //    on the same level whose location lies in the room. Number decides between several.
        var free = spaces.Where(s => !used.Contains(s.Id)).ToList();
        foreach (var room in rooms.Where(r => !matchedRooms.Contains(r.UniqueId)))
        {
            var candidates = free
                .Where(s => !used.Contains(s.Id))
                .Where(s => Math.Abs(s.LevelElevation - room.LevelElevation) <= tol.Level)
                .Where(s => IsNear(room, s, tol))
                // Inside the room's outline is enough (Spaces placed by Revit are often bounded differently);
                // area only decides when the room has no outline.
                .Where(s => room.Floor is not null || s.Area <= 0 || room.Area <= 0 || Math.Abs(s.Area - room.Area) <= tol.AreaRelative * room.Area)
                .ToList();

            if (candidates.Count > 1)
            {
                var sameNumber = candidates.Where(s => s.Number == room.Number).ToList();
                if (sameNumber.Count >= 1)
                {
                    candidates = sameNumber;
                }
            }

            switch (candidates.Count)
            {
                case 0:
                    actions.Add(new SyncAction(SyncActionKind.Create, room, null, []));
                    break;
                case 1:
                    used.Add(candidates[0].Id);
                    actions.Add(new SyncAction(SyncActionKind.Adopt, room, candidates[0], ["linked room", .. Changes(room, candidates[0], tol)]));
                    break;
                default:
                    foreach (var c in candidates)
                    {
                        used.Add(c.Id);
                    }

                    actions.Add(new SyncAction(SyncActionKind.Ambiguous, room, null, []) { Candidates = candidates });
                    break;
            }
        }

        // 3. Spaces left over.
        foreach (var space in spaces.Where(s => !used.Contains(s.Id)))
        {
            actions.Add(new SyncAction(SyncActionKind.Orphan, null, space, []));
        }

        return actions;
    }

    private static bool IsNear(RoomInfo room, SpaceInfo space, SyncTolerances tol) =>
        room.Floor is { } floor
            ? floor.Contains(space.Location) || floor.DistanceToBoundary(space.Location) <= tol.Move
            : Distance(room.Location, space.Location) <= tol.FallbackDistance;

    private static List<string> Changes(RoomInfo room, SpaceInfo space, SyncTolerances tol)
    {
        var changes = new List<string>();
        if (space.Number != room.Number)
        {
            changes.Add("number");
        }

        if (space.Name != room.Name)
        {
            changes.Add("name");
        }

        if (Math.Abs(space.LevelElevation - room.LevelElevation) > tol.Level)
        {
            changes.Add("level");
        }
        else if (room.Floor is { } floor ? !floor.Contains(space.Location) : Distance(room.Location, space.Location) > tol.Move)
        {
            changes.Add("location");
        }

        return changes;
    }

    private static double Distance(Point2 a, Point2 b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}

/// <summary>Matches a level elevation to the nearest host level.</summary>
public static class LevelMatcher
{
    /// <returns>Index into <paramref name="hostElevations"/>, or -1 if none is within <paramref name="tolerance"/>.</returns>
    public static int Match(double elevation, IReadOnlyList<double> hostElevations, double tolerance = 0.10)
    {
        var best = -1;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < hostElevations.Count; i++)
        {
            var d = Math.Abs(hostElevations[i] - elevation);
            if (d <= tolerance && d < bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }

        return best;
    }
}
