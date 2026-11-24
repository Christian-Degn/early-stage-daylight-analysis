using System.IO;
using Autodesk.Revit.DB;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Setup;

/// <summary>Loads the Space tag family and checks that it reads <c>ING_DA_sDA</c>.</summary>
internal static class SpaceTagSetup
{
    private const string Section = "Space tag";

    /// <summary>Loads the family if no family with its name is in the project. Must run inside a transaction.</summary>
    public static Family? Load(Document doc, string familyPath, SetupReport report)
    {
        var name = Path.GetFileNameWithoutExtension(familyPath);
        var existing = new FilteredElementCollector(doc)
            .OfClass(typeof(Family))
            .Cast<Family>()
            .FirstOrDefault(f => f.Name == name);
        if (existing is not null)
        {
            report.Ok(Section, $"{name} already loaded (not reloaded).");
            return existing;
        }

        if (!File.Exists(familyPath))
        {
            report.Warn(Section, $"Family file missing: {familyPath}");
            return null;
        }

        if (doc.LoadFamily(familyPath, new KeepExistingOptions(), out var family) && family is not null)
        {
            report.Changed(Section, $"{name} loaded.");
            return family;
        }

        report.Warn(Section, $"Revit could not load {name}.");
        return null;
    }

    /// <summary>Opens the family (outside any transaction) and checks that it uses the tag parameter (<c>ING_DA_sDA</c>).</summary>
    public static void CheckReadsTagParameter(Document doc, Family family, SetupReport report)
    {
        if (family.FamilyCategory?.BuiltInCategory != BuiltInCategory.OST_MEPSpaceTags)
        {
            report.Warn(Section, $"{family.Name} is not a Space tag (category: {family.FamilyCategory?.Name ?? "?"}).");
        }

        Document? familyDoc = null;
        try
        {
            familyDoc = doc.EditFamily(family);

            // Labels in a tag family refer to shared parameters that are stored as SharedParameterElements,
            // not as family parameters, so look at both.
            var shared = new FilteredElementCollector(familyDoc)
                .OfClass(typeof(SharedParameterElement))
                .Cast<SharedParameterElement>()
                .Select(p => (p.GuidValue, p.Name))
                .Concat(familyDoc.FamilyManager.Parameters
                    .Cast<FamilyParameter>()
                    .Where(p => p.IsShared)
                    .Select(p => (p.GUID, p.Definition.Name)))
                .Distinct()
                .ToList();

            var tagParameter = ParameterSchema.TagParameter;
            if (shared.Any(p => p.Item1 == tagParameter.Guid))
            {
                report.Ok(Section, $"{family.Name} reads {tagParameter.Name}.");
            }
            else
            {
                var found = shared.Count == 0 ? "none" : string.Join(", ", shared.Select(p => $"{p.Item2} ({p.Item1})"));
                report.Warn(Section, $"{family.Name} does not use {tagParameter.Name} ({tagParameter.Guid}). The tag will not show sDA. Shared parameters in the family: {found}.");
            }
        }
        catch (Exception ex)
        {
            report.Warn(Section, $"Could not open {family.Name} to check its parameters: {ex.Message}");
        }
        finally
        {
            familyDoc?.Close(false);
        }
    }

    private sealed class KeepExistingOptions : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = false;
            return false;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Project;
            overwriteParameterValues = false;
            return false;
        }
    }
}
