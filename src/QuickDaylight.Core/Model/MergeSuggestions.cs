namespace QuickDaylight.Core.Model;

/// <summary>A room and the room separation lines on its boundary.</summary>
public sealed record RoomSeparations(string RoomUid, string Number, IReadOnlyCollection<string> SeparationLineIds);

/// <summary>Rooms suggested as one analysis zone.</summary>
public sealed record MergeSuggestion(string GroupName, IReadOnlyList<string> RoomUids, IReadOnlyList<string> Numbers);

/// <summary>
/// Rooms that share a boundary made of a room separation line (not a wall) are suggested as one zone,
/// e.g. an open kitchen/living room (brief section 4). Chains (A–B, B–C) become one group.
/// </summary>
public static class MergeSuggestions
{
    public static List<MergeSuggestion> Find(IReadOnlyList<RoomSeparations> rooms)
    {
        var parent = Enumerable.Range(0, rooms.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        var firstRoomOfLine = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < rooms.Count; i++)
        {
            foreach (var line in rooms[i].SeparationLineIds)
            {
                if (firstRoomOfLine.TryGetValue(line, out var j))
                {
                    parent[Root(i)] = Root(j);
                }
                else
                {
                    firstRoomOfLine[line] = i;
                }
            }
        }

        return Enumerable.Range(0, rooms.Count)
            .GroupBy(Root)
            .Where(g => g.Count() > 1)
            .Select(g =>
            {
                var members = g.Select(i => rooms[i]).OrderBy(r => r.Number, StringComparer.OrdinalIgnoreCase).ToList();
                var numbers = members.Select(r => r.Number).ToList();
                return new MergeSuggestion(GroupName(numbers), members.Select(r => r.RoomUid).ToList(), numbers);
            })
            .OrderBy(s => s.GroupName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Readable group id stored in <c>DA_MergeGroup</c>, e.g. "1.01+1.02".</summary>
    public static string GroupName(IEnumerable<string> numbers) => string.Join("+", numbers);
}
