using Autodesk.Revit.DB;
using QuickDaylight.Core.Analysis;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Model;

namespace QuickDaylight.Revit.Model;

internal sealed partial class Extractor
{
    private void ResolveSensorFloors(IReadOnlyList<ExtractedSpace> spaces)
    {
        // Use the physical finish/top faces already extracted from the building, before adding context geometry.
        var physical = new List<HorizontalFloorFace>();
        for (var i = 0; i < _sources.Count; i++)
        {
            if (_sources[i] is { Category: "OST_Floors", SurfaceType: Br18.Floor }
                && HorizontalFloorFace.From(_surfaces[i].Vertices) is { } face)
            {
                physical.Add(face);
            }
        }

        var options = new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish };
        using var calculator = new SpatialElementGeometryCalculator(_host, options);
        foreach (var space in spaces.Where(space => space.Analysable))
        {
            var bounded = ReadBoundedFloor(calculator, space.Space);
            var result = SensorFloorResolver.Resolve(space.Floor!, space.FloorZ, bounded, physical);
            space.SensorFloorZ = result.Elevation;
            _report.SensorFloors.Add(new SensorFloorReport(space.Label, space.Space.Id.Value, space.FloorZ,
                result.BoundedElevation, result.PhysicalElevation, result.Elevation, result.Source));

            if (result.Source != SensorFloorSource.VerifiedBoundedFloor)
            {
                var why = result.Source switch
                {
                    SensorFloorSource.PhysicalFloorFallback when result.BoundedElevation is not null =>
                        "the bounded Space floor and physical floor disagree",
                    SensorFloorSource.PhysicalFloorFallback => "the bounded Space has no single floor covering the sensor grid",
                    SensorFloorSource.UnverifiedBoundedFloor => "the physical floor could not be verified over the sensor grid",
                    _ => "no single bounded or physical floor covers the sensor grid",
                };
                var reference = result.Source switch
                {
                    SensorFloorSource.PhysicalFloorFallback => "physical floor",
                    SensorFloorSource.UnverifiedBoundedFloor => "unverified bounded floor",
                    _ => "Space base",
                };
                _report.Add(IssueSeverity.Warning, IssueCode.SensorFloorFallback,
                    $"{space.Label}: using {reference} at {result.Elevation:0.000} m because {why}.", space.Space.Id.Value,
                    space.Label, inHost: true);
            }
        }
    }

    private List<HorizontalFloorFace> ReadBoundedFloor(SpatialElementGeometryCalculator calculator, SpatialElement space)
    {
        try
        {
            if (!SpatialElementGeometryCalculator.CanCalculateGeometry(space))
            {
                return [];
            }

            var geometry = calculator.CalculateSpatialElementGeometry(space).GetGeometry();
            var floors = new List<HorizontalFloorFace>();
            foreach (Face face in geometry.Faces)
            {
                if (face is PlanarFace { FaceNormal.Z: < -0.999 })
                {
                    // Revit returns host coordinates for the host Space, including where links bound it.
                    foreach (var (points, _) in Polygons(face, Autodesk.Revit.DB.Transform.Identity))
                    {
                        if (HorizontalFloorFace.From(points) is { } floor)
                        {
                            floors.Add(floor);
                        }
                    }
                }
            }

            return floors;
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            // Model check reports which fallback elevation was used.
            return [];
        }
    }
}
