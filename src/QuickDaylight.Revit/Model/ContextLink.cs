using Autodesk.Revit.DB;
using QuickDaylight.Core.Simplifier;

namespace QuickDaylight.Revit.Model;

/// <summary>A placed model used solely as shading context.</summary>
internal sealed record ContextLink(string Id, string Name, Document Document, Transform Transform, Phase? Phase)
{
    public static IEnumerable<ContextLink> Loaded(Document host, LinkedModel? primary)
    {
        foreach (var context in Read(host, Transform.Identity, primary?.Instance))
        {
            yield return context;
        }

        // Attached links in the primary model are available in the host too. An overlay is local to the primary.
        if (primary is not null)
        {
            foreach (var context in Read(primary.Document, primary.Transform, null, primary.Instance))
            {
                yield return context;
            }
        }
    }

    private static IEnumerable<ContextLink> Read(
        Document owner, Transform parentTransform, RevitLinkInstance? exclude, RevitLinkInstance? parent = null)
    {
        foreach (var instance in new FilteredElementCollector(owner).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
        {
            if (instance.Id == exclude?.Id || instance.GetLinkDocument() is not { } doc)
            {
                continue;
            }

            if (parent is not null && owner.GetElement(instance.GetTypeId()) is RevitLinkType { AttachmentType: AttachmentType.Overlay })
            {
                continue;
            }

            var phase = doc.Phases.Size > 0 ? doc.Phases.get_Item(doc.Phases.Size - 1) : null;
            var id = parent is null ? instance.UniqueId : $"{parent.UniqueId}/{instance.UniqueId}";
            var name = parent is null ? instance.Name : $"{instance.Name} (in {owner.Title})";
            yield return new ContextLink(id, name, doc, parentTransform.Multiply(instance.GetTotalTransform()), phase);
        }
    }
}

internal sealed record ContextSelection
{
    public HashSet<string> LinkIds { get; init; } = [];
    public Dictionary<string, bool> GenericShading { get; init; } = new(StringComparer.Ordinal);

    public bool IncludesGenericType(string familyType) =>
        GenericShading.TryGetValue(familyType, out var included) ? included : SimplifierRules.IsBalcony(familyType);
}
