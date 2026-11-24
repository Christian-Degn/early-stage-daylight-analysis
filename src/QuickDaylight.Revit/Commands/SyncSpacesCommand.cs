using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using QuickDaylight.Core.Output;
using QuickDaylight.Core.Spaces;
using QuickDaylight.Revit.Model;
using QuickDaylight.Revit.Ui;

namespace QuickDaylight.Revit.Commands;

/// <summary>
/// Creates one MEP Space per placed, enclosed room in the linked model and keeps them in sync (brief section 4).
/// Settings stored on Spaces (usage, exclude, glass override, merge group) are never changed.
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class SyncSpacesCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        var doc = uiapp.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("Quick Daylight", "Open a project (not a family).");
            return Result.Cancelled;
        }

        if (!SpaceParameters.IsSetUp(doc))
        {
            TaskDialog.Show("Quick Daylight", "Run Setup first. The Spaces need the Quick Daylight parameters.");
            return Result.Cancelled;
        }

        var link = LinkedModel.Select(uiapp, doc);
        if (link is null)
        {
            return Result.Cancelled;
        }

        var turnOnRoomBounding = false;
        if (!link.IsRoomBounding(doc))
        {
            var answer = TaskDialog.Show(
                "Quick Daylight",
                $"The link \"{link.Name}\" is not room bounding, so Spaces cannot find the walls of the linked model.\n\nTurn on Room Bounding for the link?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
            if (answer != TaskDialogResult.Yes)
            {
                return Result.Cancelled;
            }

            turnOnRoomBounding = true;
        }

        var rooms = link.ReadRooms();
        var usable = rooms.Where(r => r.Enclosed).ToList();
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
        var levelZ = levels.Select(l => RevitConvert.M(l.ProjectElevation)).ToList();
        var spaces = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_MEPSpaces).WhereElementIsNotElementType().Cast<Space>().ToList();
        var spaceById = spaces.ToDictionary(s => s.Id.Value);
        var roomByUid = usable.ToDictionary(r => r.Info.UniqueId);

        var plan = SpaceSyncPlanner.Plan(usable.Select(r => r.Info).ToList(), spaces.Select(ToInfo).ToList());

        var report = new StringBuilder();
        var counts = new Dictionary<string, int>();
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        var problems = new List<string>();
        var touched = new List<(Space Space, LinkedRoom Room)>();

        WarningSwallower swallower;
        using (var t = WarningSwallower.Start(doc, "Quick Daylight: Sync Spaces", out swallower))
        {
            if (turnOnRoomBounding && !link.SetRoomBounding(doc))
            {
                problems.Add("Could not turn on Room Bounding for the link. Do it in the link's type properties.");
            }

            foreach (var action in plan)
            {
                var room = action.Room is null ? null : roomByUid[action.Room.UniqueId];
                var space = action.Space is null ? null : spaceById[action.Space.Id];
                switch (action.Kind)
                {
                    case SyncActionKind.Create:
                        var levelIndex = LevelMatcher.Match(room!.Info.LevelElevation, levelZ);
                        if (levelIndex < 0)
                        {
                            Count("skipped – no level");
                            problems.Add($"{Label(room.Info)}: no host level at {room.Info.LevelElevation:0.00} m. Create or copy/monitor the level, then sync again.");
                            break;
                        }

                        var created = Create(doc, levels[levelIndex], room, link);
                        touched.Add((created, room));
                        Count("created");
                        break;

                    case SyncActionKind.Update or SyncActionKind.Adopt:
                        Update(space!, room!, action.Changes, link, problems);
                        touched.Add((space!, room!));
                        Count(action.Kind == SyncActionKind.Adopt ? "re-linked (matched by position)" : "updated");
                        break;

                    case SyncActionKind.Unchanged:
                        EnsureUsage(space!);
                        Count("unchanged");
                        break;

                    case SyncActionKind.Ambiguous:
                        Count("ambiguous");
                        problems.Add($"{Label(action.Room!)}: several Spaces could belong to it ({string.Join(", ", action.Candidates.Select(c => $"{c.Number} [id {c.Id}]"))}). Delete the wrong ones or set DA_LinkedRoomUid, then sync again.");
                        break;

                    case SyncActionKind.Orphan:
                        SpaceParameters.SetText(space!, ParameterSchema.Status, "Warning");
                        Count("room gone (kept)");
                        problems.Add($"Space {action.Space!.Number} {action.Space.Name} [id {action.Space.Id}]: its room is no longer in the link. Kept so its settings are not lost; delete it if it is not needed.");
                        break;
                }
            }

            doc.Regenerate();
            foreach (var (space, room) in touched)
            {
                if (space.Area <= 0)
                {
                    problems.Add($"Space {Label(room.Info)} [id {space.Id.Value}] is not enclosed. Check that the link is room bounding and the room is closed by walls or room separation lines.");
                }
            }

            t.Commit();
        }

        var notPlaced = rooms.Count(r => !r.Placed);
        var notEnclosed = rooms.Count(r => r.Placed && !r.Enclosed);
        report.AppendLine($"Linked model: {link.Name}");
        report.AppendLine($"Rooms in link: {rooms.Count} ({usable.Count} placed and enclosed, {notPlaced} not placed, {notEnclosed} not enclosed)");
        report.AppendLine();
        foreach (var kv in counts.OrderBy(kv => kv.Key))
        {
            report.AppendLine($"  {kv.Key}: {kv.Value}");
        }

        if (problems.Count > 0)
        {
            report.AppendLine();
            report.AppendLine($"To check ({problems.Count}):");
            foreach (var p in problems)
            {
                report.AppendLine("  • " + p);
            }
        }

        if (notEnclosed > 0)
        {
            report.AppendLine();
            report.AppendLine("Rooms not enclosed in the link are skipped:");
            foreach (var r in rooms.Where(r => r.Placed && !r.Enclosed))
            {
                report.AppendLine($"  • {Label(r.Info)}");
            }
        }

        if (swallower.Warnings.Count > 0)
        {
            report.AppendLine();
            report.AppendLine($"Revit warnings suppressed: {swallower.Warnings.Count} (e.g. \"{swallower.Warnings[0]}\")");
        }

        ReportWindow.Show(uiapp, "Quick Daylight – Create/Sync Spaces", problems.Count == 0 ? "Spaces are in sync with the linked rooms." : $"Spaces synced. {problems.Count} item(s) to check.", report.ToString());
        return Result.Succeeded;
    }

    private static SpaceInfo ToInfo(Space s) => new(
        s.Id.Value,
        SpaceParameters.GetText(s, ParameterSchema.LinkedRoomUid),
        SpaceParameters.Number(s),
        SpaceParameters.Name(s),
        s.Level is { } l ? RevitConvert.M(l.ProjectElevation) : 0,
        s.Location is LocationPoint lp ? RevitConvert.P2(lp.Point) : default,
        RevitConvert.M(RevitConvert.M(s.Area)));

    private static Space Create(Document doc, Level level, LinkedRoom room, LinkedModel link)
    {
        var p = link.Transform.OfPoint(((LocationPoint)room.Room.Location).Point);
        var space = doc.Create.NewSpace(level, new UV(p.X, p.Y));
        space.get_Parameter(BuiltInParameter.ROOM_NAME)?.Set(room.Info.Name);
        space.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.Set(room.Info.Number);
        SpaceParameters.SetText(space, ParameterSchema.LinkedRoomUid, room.Info.UniqueId);
        EnsureUsage(space);
        SetHeight(space, level, room);
        return space;
    }

    private static void Update(Space space, LinkedRoom room, IReadOnlyList<string> changes, LinkedModel link, List<string> problems)
    {
        SpaceParameters.SetText(space, ParameterSchema.LinkedRoomUid, room.Info.UniqueId);
        if (changes.Contains("name"))
        {
            space.get_Parameter(BuiltInParameter.ROOM_NAME)?.Set(room.Info.Name);
        }

        if (changes.Contains("number"))
        {
            space.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.Set(room.Info.Number);
        }

        if (changes.Contains("level"))
        {
            problems.Add($"{Label(room.Info)}: the room is now on another level. Delete Space [id {space.Id.Value}] and sync again (copy its settings first).");
        }
        else if (changes.Contains("location") && space.Location is LocationPoint lp)
        {
            var target = link.Transform.OfPoint(((LocationPoint)room.Room.Location).Point);
            ElementTransformUtils.MoveElement(space.Document, space.Id, new XYZ(target.X - lp.Point.X, target.Y - lp.Point.Y, 0));
        }

        if (space.Level is { } level)
        {
            SetHeight(space, level, room);
        }

        EnsureUsage(space);
    }

    private static void SetHeight(Space space, Level level, LinkedRoom room)
    {
        space.UpperLimit = level;
        space.BaseOffset = room.Room.BaseOffset;
        space.LimitOffset = room.Room.BaseOffset + room.Room.UnboundedHeight;
    }

    /// <summary>Default usage Bolig, set only when empty.</summary>
    private static void EnsureUsage(Space space)
    {
        if (string.IsNullOrWhiteSpace(SpaceParameters.GetText(space, ParameterSchema.Usage)))
        {
            SpaceParameters.SetText(space, ParameterSchema.Usage, "Bolig");
        }
    }

    private static string Label(RoomInfo r) => $"{r.Number} {r.Name}".Trim();
}
