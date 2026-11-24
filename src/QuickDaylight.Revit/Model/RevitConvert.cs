using System.Numerics;
using Autodesk.Revit.DB;
using QuickDaylight.Core.Geometry;

namespace QuickDaylight.Revit.Model;

/// <summary>Revit internal units (feet) → analysis model (metres).</summary>
internal static class RevitConvert
{
    public const double FeetToMetres = 0.3048;

    public static double M(double feet) => feet * FeetToMetres;

    public static double Ft(double metres) => metres / FeetToMetres;

    public static Vector3 V(XYZ p) => new((float)(p.X * FeetToMetres), (float)(p.Y * FeetToMetres), (float)(p.Z * FeetToMetres));

    public static Point2 P2(XYZ p) => new(p.X * FeetToMetres, p.Y * FeetToMetres);

    /// <summary>The <c>BuiltInCategory</c> name ("OST_Walls"), or "" for elements without a category.</summary>
    public static string CategoryKey(Element e) => e.Category is { } c ? c.BuiltInCategory.ToString() : "";
}
