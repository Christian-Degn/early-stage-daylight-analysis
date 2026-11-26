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
/// Links existing MEP Spaces to the rooms of the linked model and, if the user agrees, creates Spaces for rooms
/// that have none. Existing Spaces are never renamed, renumbered, moved, resized or deleted: they may belong to
/// another discipline (e.g. a ventilation model). Spaces are analysed whether or not they have a room.
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class SyncSpacesCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) => Run(commandData.Application);

    /// <summary>The command without its ExternalCommandData, so the Dagslys window can offer it.</summary>
    internal static Result Run(UIApplication uiapp)
    {
        var doc = uiapp.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("Early Stage Daylight", "Open a project (not a family).");
            return Result.Cancelled;
        }

        if (!SpaceParameters.IsSetUp(doc))
        {
            TaskDialog.Show("Early Stage Daylight", "Run Setup first. The Spaces need the Early Stage Daylight parameters.");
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
                "Early Stage Daylight",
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

        // Creating Spaces changes the model of whoever owns the Spaces, so ask first.
        var toCreate = plan.Where(a => a.Kind == SyncActionKind.Create).ToList();
        var create = false;
        if (toCreate.Count > 0)
        {
            var dialog = new TaskDialog("Early Stage Daylight")
            {
                MainInstruction = $"{toCreate.Count} room(s) in the linked model have no Space.",
                MainContent = "Create Spaces for them? Name and number are copied from the room.\n\n" +
                              "Choose No in a model where the Spaces belong to another discipline. Rooms without a Space are not analysed.",
                CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No | TaskDialogCommonButtons.Cancel,
                DefaultButton = spaces.Count == 0 ? TaskDialogResult.Yes : TaskDialogResult.No,
            };
            var answer = dialog.Show();
            if (answer == TaskDialogResult.Cancel)
            {
                return Result.Cancelled;
            }

            create = answer == TaskDialogResult.Yes;
        }

        var counts = new Dictionary<string, int>();
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        var problems = new List<string>();
        var created = new List<(Space Space, LinkedRoom Room)>();

        WarningSwallower swallower;
        using (var t = WarningSwallower.Start(doc, "Early Stage Daylight: Sync Spaces", out swallower))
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
                    case SyncActionKind.Create when !create:
                        Count("rooms without a Space (not created)");
                        break;

                    case SyncActionKind.Create:
                        var levelIndex = LevelMatcher.Match(room!.Info.LevelElevation, levelZ);
                        if (levelIndex < 0)
                        {
                            Count("rooms skipped – no level");
                            problems.Add($"{Label(room.Info)}: no level at {room.Info.LevelElevation:0.00} m in this project. Create or copy/monitor the level, then sync again.");
                            break;
                        }

                        created.Add((Create(doc, levels[levelIndex], room, link), room));
                        Count("Spaces created");
                        break;

                    case SyncActionKind.Adopt:
                        SpaceParameters.SetText(space!, ParameterSchema.LinkedRoomUid, room!.Info.UniqueId);
                        EnsureUsage(space!);
                        Count("Spaces linked to a room (by position)");
                        break;

                    case SyncActionKind.Update or SyncActionKind.Unchanged:
                        EnsureUsage(space!);
                        Count("Spaces already linked");
                        break;

                    case SyncActionKind.Ambiguous:
                        Count("rooms with several Spaces");
                        problems.Add($"{Label(action.Room!)}: several Spaces lie in this room ({string.Join(", ", action.Candidates.Select(c => $"{c.Number} [id {c.Id}]"))}). They are all analysed separately; merge or delete Spaces if that is not intended.");
                        foreach (var c in action.Candidates)
                        {
                            EnsureUsage(spaceById[c.Id]);
                        }

                        break;

                    case SyncActionKind.Orphan:
                        EnsureUsage(space!);
                        if (!string.IsNullOrEmpty(action.Space!.LinkedRoomUid))
                        {
                            // The room is gone: forget it, the Space is still analysed on its own.
                            SpaceParameters.SetText(space!, ParameterSchema.LinkedRoomUid, "");
                        }

                        Count("Spaces without a room (analysed on their own boundary)");
                        break;
                }
            }

            doc.Regenerate();
            foreach (var (space, room) in created.Where(c => c.Space.Area <= 0))
            {
                problems.Add($"New Space {Label(room.Info)} [id {space.Id.Value}] is not enclosed. Check that the link is room bounding and the room is closed by walls or separation lines.");
            }

            t.Commit();
        }

        var report = new StringBuilder();
        report.AppendLine($"Linked model: {link.Name}");
        report.AppendLine($"Rooms in link: {rooms.Count} ({usable.Count} placed and enclosed)   Spaces before: {spaces.Count}");
        report.AppendLine();
        foreach (var kv in counts.OrderBy(kv => kv.Key))
        {
            report.AppendLine($"  {kv.Key}: {kv.Value}");
        }

        report.AppendLine();
        report.AppendLine("Existing Spaces were not renamed, renumbered, moved or resized. Only Early Stage Daylight parameters were written.");

        if (problems.Count > 0)
        {
            report.AppendLine();
            report.AppendLine($"To check ({problems.Count}):");
            foreach (var p in problems)
            {
                report.AppendLine("  • " + p);
            }
        }

        if (swallower.Warnings.Count > 0)
        {
            report.AppendLine();
            report.AppendLine($"Revit warnings suppressed: {swallower.Warnings.Count} (e.g. \"{swallower.Warnings[0]}\")");
        }

        ReportWindow.Show(uiapp, "Early Stage Daylight – Create/Sync Spaces", problems.Count == 0 ? "Spaces are linked to the rooms." : $"Spaces synced. {problems.Count} item(s) to check.", report.ToString());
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
        return space;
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
