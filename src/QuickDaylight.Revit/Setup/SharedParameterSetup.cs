using Autodesk.Revit.DB;
using QuickDaylight.Core.Output;

namespace QuickDaylight.Revit.Setup;

/// <summary>Adds the Early Stage Daylight shared parameters to MEP Spaces (brief section 8.1).</summary>
internal static class SharedParameterSetup
{
    private const string Section = "Shared parameters on Spaces";

    /// <summary>
    /// Opens the bundled shared parameter file (switching Revit's setting temporarily and restoring it),
    /// then adds or extends instance bindings on MEP Spaces. Must run inside a transaction.
    /// </summary>
    public static void Run(Document doc, string sharedParameterFile, SetupReport report)
    {
        var app = doc.Application;
        var original = app.SharedParametersFilename;
        try
        {
            app.SharedParametersFilename = sharedParameterFile;
            var file = app.OpenSharedParameterFile()
                ?? throw new InvalidOperationException($"Revit could not open {sharedParameterFile}.");

            var spaces = Category.GetCategory(doc, BuiltInCategory.OST_MEPSpaces);
            foreach (var spec in ParameterSchema.SpaceParameters)
            {
                var definition = file.Groups.get_Item(spec.Group)?.Definitions.get_Item(spec.Name) as ExternalDefinition;
                if (definition is null || definition.GUID != spec.Guid)
                {
                    report.Warn(Section, $"{spec.Name}: not found in the bundled shared parameter file.");
                    continue;
                }

                Ensure(doc, spec, definition, spaces, report);
            }
        }
        finally
        {
            app.SharedParametersFilename = original;
        }
    }

    private static void Ensure(Document doc, SharedParameterSpec spec, ExternalDefinition definition, Category spaces, SetupReport report)
    {
        // A non-shared project parameter or a different shared parameter with the same name blocks ours.
        var clash = FindBoundByName(doc, spec.Name);
        if (clash is not null && !IsShared(doc, clash, spec.Guid))
        {
            report.Warn(Section, $"{spec.Name}: the project already has a different parameter with this name. Rename or delete it, then run Setup again.");
            return;
        }

        var existing = SharedParameterElement.Lookup(doc, spec.Guid);
        if (existing is not null)
        {
            var internalDef = existing.GetDefinition();
            var binding = doc.ParameterBindings.get_Item(internalDef);
            switch (binding)
            {
                case InstanceBinding instance when instance.Categories.Contains(spaces):
                    report.Ok(Section, spec.Name);
                    return;
                case InstanceBinding instance:
                    instance.Categories.Insert(spaces);
                    if (doc.ParameterBindings.ReInsert(internalDef, instance, internalDef.GetGroupTypeId()))
                    {
                        report.Changed(Section, $"{spec.Name}: added to Spaces (it was already on other categories).");
                    }
                    else
                    {
                        report.Warn(Section, $"{spec.Name}: could not add it to Spaces.");
                    }

                    return;
                case TypeBinding:
                    report.Warn(Section, $"{spec.Name}: exists as a type parameter. It must be an instance parameter on Spaces.");
                    return;
            }
        }

        var categories = doc.Application.Create.NewCategorySet();
        categories.Insert(spaces);
        var newBinding = doc.Application.Create.NewInstanceBinding(categories);
        if (doc.ParameterBindings.Insert(definition, newBinding, GroupTypeId.AnalysisResults))
        {
            report.Changed(Section, $"{spec.Name}: created.");
        }
        else
        {
            report.Warn(Section, $"{spec.Name}: Revit refused to add it.");
        }
    }

    private static Definition? FindBoundByName(Document doc, string name)
    {
        var it = doc.ParameterBindings.ForwardIterator();
        while (it.MoveNext())
        {
            if (it.Key is Definition d && d.Name == name)
            {
                return d;
            }
        }

        return null;
    }

    private static bool IsShared(Document doc, Definition definition, Guid guid) =>
        definition is InternalDefinition internalDef
        && doc.GetElement(internalDef.Id) is SharedParameterElement shared
        && shared.GuidValue == guid;
}
