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
            var (bounded, geometrySource) = ReadBoundedFloor(calculator, space.Space);
            var result = SensorFloorResolver.Resolve(space.Floor!, space.FloorZ, bounded, physical);
            space.SensorFloorZ = result.Elevation;
            _report.SensorFloors.Add(new SensorFloorReport(space.Label, space.Space.Id.Value, space.FloorZ,
                result.BoundedElevation, result.PhysicalElevation, result.Elevation, result.Source)
            {
                GeometrySource = geometrySource,
            });

            if (result.Source != SensorFloorSource.VerifiedBoundedFloor)
            {
                var zone = _source.ZoneName;
                var message = result.Source switch
                {
                    SensorFloorSource.BoundedFloorMismatch =>
                        $"Using bounded {zone} bottom at {result.Elevation:0.000} m. The extracted floor is at {result.PhysicalElevation:0.000} m.",
                    SensorFloorSource.UnverifiedBoundedFloor =>
                        $"Using bounded {zone} bottom at {result.Elevation:0.000} m. No single extracted floor could confirm it.",
                    SensorFloorSource.PhysicalFloorFallback =>
                        $"Using extracted floor at {result.Elevation:0.000} m. No single bounded {zone} bottom covers the sensor grid.",
                    _ => $"Using {zone} base at {result.Elevation:0.000} m. Neither geometry source provided a single floor.",
                };
                var issue = result.Source is SensorFloorSource.BoundedFloorMismatch or SensorFloorSource.UnverifiedBoundedFloor
                    ? IssueCode.SensorFloorGeometryCheck : IssueCode.SensorFloorFallback;
                _report.Add(IssueSeverity.Warning, issue, $"{space.Label}: {message}", space.Space.Id.Value,
                    space.Label, inHost: true);
            }
        }
    }

    private (List<HorizontalFloorFace> Faces, string? Source) ReadBoundedFloor(
        SpatialElementGeometryCalculator calculator, SpatialElement space)
    {
        try
        {
            var shell = space switch
            {
                Autodesk.Revit.DB.Mechanical.Space mep => mep.ClosedShell,
                Autodesk.Revit.DB.Architecture.Room room => room.ClosedShell,
                _ => null,
            };
            var floors = ReadBottomFaces(Faces(shell));
            if (floors.Count > 0)
            {
                return (floors, "ClosedShell");
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            // Some models have no accessible shell. Try Revit's spatial geometry calculator next.
        }

        try
        {
            if (!SpatialElementGeometryCalculator.CanCalculateGeometry(space))
            {
                return ([], null);
            }

            var geometry = calculator.CalculateSpatialElementGeometry(space).GetGeometry();
            var floors = ReadBottomFaces(geometry.Faces.Cast<Face>());
            return (floors, floors.Count == 0 ? null : "SpatialElementGeometryCalculator");
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            // Model check reports which fallback elevation was used.
            return ([], null);
        }
    }

    private List<HorizontalFloorFace> ReadBottomFaces(IEnumerable<Face> faces)
    {
        // Spatial geometry is already in host coordinates, even where linked faces bound it.
        return faces.OfType<PlanarFace>().Where(face => face.FaceNormal.Z < -0.999)
            .SelectMany(face => Polygons(face, Autodesk.Revit.DB.Transform.Identity))
            .Select(polygon => HorizontalFloorFace.From(polygon.Points))
            .OfType<HorizontalFloorFace>().ToList();
    }
}
