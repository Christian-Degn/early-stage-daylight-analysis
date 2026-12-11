using System.Numerics;
using Autodesk.Revit.DB;
using QuickDaylight.Core.Geometry;
using QuickDaylight.Core.Simplifier;

namespace QuickDaylight.Revit.Model;

internal sealed record WindowPanel(string Key, string Label, Rect Outline, double Depth, GlassFace Face);

internal sealed record WindowPanelGeometry(Rect Opening, IReadOnlyList<WindowPanel> Panels)
{
    public WindowPanel? Match(string key)
    {
        WindowPanel? match = null;
        foreach (var panel in Panels.Where(panel => panel.Key == key))
        {
            if (match is not null)
            {
                return null;
            }

            match = panel;
        }

        return match;
    }
}

/// <summary>Reads selectable solids for a single window or an instance with a saved panel correction.</summary>
internal static class LinkedWindowPanels
{
    internal static WindowPanelGeometry Read(AnalysisSource source, FamilyInstance window, GeometryElement? geometry)
    {
        var inverse = window.GetTransform().Inverse;
        var origin = source.Transform.OfPoint(window.GetTransform().Origin);
        var facing = source.Transform.OfVector(window.FacingOrientation);
        var frame = PlaneFrame.FromNormal(RevitConvert.V(origin), RevitConvert.V(facing));

        var all = new List<Vector3>();
        var candidates = new List<WindowPanel>();
        foreach (var solid in Solids(geometry))
        {
            var local = new List<Vector3>();
            var faces = new List<(GlassFace Face, Rect Rect, double ProjectedArea, double Depth, ElementId Material)>();
            foreach (Face face in solid.Faces)
            {
                var mesh = face.Triangulate();
                var points = new List<Vector3>(mesh.Vertices.Count);
                foreach (var point in mesh.Vertices)
                {
                    points.Add(RevitConvert.V(source.Transform.OfPoint(point)));
                    local.Add(RevitConvert.V(inverse.OfPoint(point)));
                }

                all.AddRange(points);
                if (face is not PlanarFace planar || points.Count < 3)
                {
                    continue;
                }

                var normal = RevitConvert.V(source.Transform.OfVector(planar.FaceNormal));
                var area = face.Area * RevitConvert.FeetToMetres * RevitConvert.FeetToMetres;
                var projected = area * Math.Abs(Vector3.Dot(Vector3.Normalize(normal), frame.N));
                var rect = Bounds(points, frame);
                if (projected >= 0.01 && projected >= 0.9 * rect.Area && rect.Width >= 0.04 && rect.Height >= 0.04)
                {
                    faces.Add((new GlassFace(points, area, normal), rect, projected,
                        points.Average(point => frame.ToLocal(point).W), face.MaterialElementId));
                }
            }

            if (faces.Count == 0)
            {
                continue;
            }

            var best = faces.OrderByDescending(face => Math.Round(face.ProjectedArea, 5))
                .ThenByDescending(face => face.Depth).First();
            var min = local.Aggregate(Vector3.Min);
            var max = local.Aggregate(Vector3.Max);
            // Instance coordinates survive link relocation, rotation and mirroring. Quantisation tolerates API roundoff.
            var bounds = new[] { min.X, min.Y, min.Z, max.X, max.Y, max.Z };
            var key = FormattableString.Invariant(
                $"{string.Join(",", bounds.Select(value => ((int)Math.Round(value * 1000)).ToString(System.Globalization.CultureInfo.InvariantCulture)))}:{Math.Round(Math.Abs(solid.Volume) * Math.Pow(RevitConvert.FeetToMetres * 100, 3))}");
            var style = solid.GraphicsStyleId == ElementId.InvalidElementId ? null
                : (source.Geometry.GetElement(solid.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
            var material = best.Material == ElementId.InvalidElementId ? null : source.Geometry.GetElement(best.Material)?.Name;
            var label = string.Join(" · ", new[] { style, material }.Where(value => !string.IsNullOrWhiteSpace(value)));
            if (label.Length == 0)
            {
                label = "Panel solid";
            }

            candidates.Add(new WindowPanel(key, label, best.Rect, best.Depth, best.Face));
        }

        return new WindowPanelGeometry(all.Count == 0 ? default : Bounds(all, frame),
            candidates.OrderBy(panel => panel.Outline.U0).ThenBy(panel => panel.Outline.V0).ThenBy(panel => panel.Depth).ToList());
    }

    private static Rect Bounds(IEnumerable<Vector3> points, PlaneFrame frame)
    {
        var projected = points.Select(point => frame.ToLocal(point)).ToList();
        return new Rect(projected.Min(point => point.U), projected.Min(point => point.V),
            projected.Max(point => point.U), projected.Max(point => point.V));
    }

    private static IEnumerable<Solid> Solids(GeometryElement? geometry)
    {
        if (geometry is null)
        {
            yield break;
        }

        foreach (var part in geometry)
        {
            switch (part)
            {
                case Solid { Faces.Size: > 0 } solid:
                    yield return solid;
                    break;
                case GeometryInstance instance:
                    foreach (var nested in Solids(instance.GetInstanceGeometry()))
                    {
                        yield return nested;
                    }

                    break;
            }
        }
    }
}
