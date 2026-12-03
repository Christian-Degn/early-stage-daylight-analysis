using System.Numerics;
using Autodesk.Revit.DB;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Materials;
using QuickDaylight.Core.Model;
using Surface = QuickDaylight.Core.Geometry.Surface;

namespace QuickDaylight.Revit.Model;

internal sealed partial class Extractor
{
    private static readonly HashSet<string> ContextCategories = new(StringComparer.Ordinal)
    {
        "OST_Walls", "OST_Floors", "OST_Roofs", "OST_Ceilings", "OST_StructuralFraming", "OST_StructuralColumns",
        "OST_Columns", "OST_CurtainWallPanels", "OST_CurtainWallMullions", "OST_Windows", "OST_Doors",
        "OST_Mass", "OST_GenericModel", "OST_Site", "OST_Topography", "OST_Toposolid", "OST_BuildingPad",
        "OST_Planting", "OST_Hardscape", "OST_Parking", "OST_Roads",
    };

    private static readonly HashSet<string> TerrainCategories = new(StringComparer.Ordinal)
    {
        "OST_Topography", "OST_Toposolid", "OST_Site", "OST_Planting", "OST_BuildingPad", "OST_Hardscape",
        "OST_Parking", "OST_Roads",
    };

    private void ExtractContextGeometry(ContextSelection selection)
    {
        var selected = selection.LinkIds;
        if (selected.Count == 0)
        {
            return;
        }

        var options = new Options { DetailLevel = ViewDetailLevel.Medium, ComputeReferences = false };
        var links = _source.LoadedContextLinks().Where(link => selected.Contains(link.Id)).ToList();
        if (links.Count != selected.Count)
        {
            _report.Add(IssueSeverity.Warning, IssueCode.Other,
                $"{selected.Count - links.Count} saved shading link(s) are unloaded or missing.");
        }

        for (var i = 0; i < links.Count; i++)
        {
            var link = links[i];
            var before = _surfaces.Count;
            var materialNames = new Dictionary<long, string>();
            foreach (var element in new FilteredElementCollector(link.Document).WhereElementIsNotElementType())
            {
                var category = RevitConvert.CategoryKey(element);
                if ((!ContextCategories.Contains(category) && element is not (DirectShape or ImportInstance)) ||
                    element.ViewSpecific || !IsCurrent(element, link.Phase))
                {
                    continue;
                }

                try
                {
                    AddContextElement(link, i, element, category, options, materialNames);
                }
                catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
                {
                    _report.Add(IssueSeverity.Warning, IssueCode.Other,
                        $"Could not read shading geometry in {link.Name}: {element.Name} ({ex.Message})", element.Id.Value);
                }
            }

            var count = _surfaces.Count - before;
            _report.ContextLinks.Add(new ContextLinkReport(link.Id, link.Name, count));
            if (count == 0)
            {
                _report.Add(IssueSeverity.Warning, IssueCode.Other, $"No shading surfaces were read from {link.Name}.");
            }
        }
    }

    private void AddContextElement(
        ContextLink link, int index, Element element, string category, Options options, Dictionary<long, string> materialNames)
    {
        if (element is Wall { CurtainGrid: not null } || element.get_Geometry(options) is not { } geometry)
        {
            return;
        }

        var material = TerrainCategories.Contains(category) ? Br18.Terrain : Br18.SurroundingBuilding;
        var uid = $"{link.Id}:{element.UniqueId}";
        var family = FamilyName(element);
        var name = $"context_{index}_{element.Id.Value}";
        var surfaceIndex = 0;
        var triangles = 0;

        void AddPolygon(List<Vector3> points, ElementId materialId)
        {
            if (!materialNames.TryGetValue(materialId.Value, out var materialName))
            {
                materialName = materialId != ElementId.InvalidElementId && link.Document.GetElement(materialId) is Material revitMaterial
                    ? revitMaterial.Name
                    : "";
                materialNames.Add(materialId.Value, materialName);
            }

            var source = new SurfaceSource(uid, element.Id.Value, category, family, materialName, material, false)
            {
                ContextLinkId = link.Id,
            };
            AddOpaque(new Surface($"{name}_{surfaceIndex++}", material, points), source);
            triangles += points.Count - 2;
        }

        foreach (var part in ContextParts(geometry))
        {
            if (part is Face face)
            {
                foreach (var (points, _) in Polygons(face, link.Transform))
                {
                    AddPolygon(points, face.MaterialElementId);
                }
            }
            else if (part is Mesh mesh)
            {
                foreach (var points in MeshPolygons(mesh, link.Transform))
                {
                    AddPolygon(points, mesh.MaterialElementId);
                }
            }
        }

        if (triangles > 0)
        {
            _report.Triangles.Add(Short(category), family, triangles);
        }
    }

    private static IEnumerable<List<Vector3>> MeshPolygons(Mesh mesh, Transform transform)
    {
        for (var i = 0; i < mesh.NumTriangles; i++)
        {
            var triangle = mesh.get_Triangle(i);
            var a = RevitConvert.V(transform.OfPoint(triangle.get_Vertex(0)));
            var b = RevitConvert.V(transform.OfPoint(triangle.get_Vertex(1)));
            var c = RevitConvert.V(transform.OfPoint(triangle.get_Vertex(2)));
            if (Vector3.Cross(b - a, c - a).LengthSquared() > 1e-12f)
            {
                yield return [a, b, c];
            }
        }
    }

    private static IEnumerable<GeometryObject> ContextParts(GeometryElement geometry)
    {
        foreach (var obj in geometry)
        {
            switch (obj)
            {
                case Solid solid:
                    foreach (Face face in solid.Faces)
                    {
                        yield return face;
                    }

                    break;
                case Mesh mesh:
                    yield return mesh;
                    break;
                case GeometryInstance instance when instance.GetInstanceGeometry() is { } nested:
                    foreach (var item in ContextParts(nested))
                    {
                        yield return item;
                    }

                    break;
            }
        }
    }
}
