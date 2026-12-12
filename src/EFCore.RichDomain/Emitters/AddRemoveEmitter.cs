using System.Collections.Generic;
using System.Linq;
using EFCore.RichDomain.Model;

namespace EFCore.RichDomain.Emitters;

/// <summary>
/// Emits the in-memory relationship methods of a collection navigation decorated with <c>[GenerateAddRemove]</c>.
/// <list type="bullet">
///   <item>One-to-many: <c>addTo{Name}</c> / <c>removeFrom{Name}</c>. Add is memory only (SaveChanges finds the new
///   child); remove also takes the child out of its other parents' paired sets and removes it through its own
///   context, if it has one.</item>
///   <item>Many-to-many (the inverse is a collection): <c>link{Name}</c> / <c>unlink{Name}Async</c>. Both change the
///   two sets only, and SaveChanges inserts or deletes the join row. Unlink first loads a pair that is not in memory
///   (one filtered navigation query), unless memory rules it out.</item>
/// </list>
/// The element must be a <c>[ModelEntity]</c>; otherwise nothing is emitted.
/// </summary>
internal static class AddRemoveEmitter
{
    public static void Emit(
        IndentedWriter w,
        EntityModel owner,
        NavigationField collection,
        EntityGraph graph)
    {
        if (!collection.IsCollection || !collection.HasGenerateAddRemove)
            return;

        var parameterName = ToCamelCase(collection.ElementTypeShortName);

        // remove needs the element's _context, which only a [ModelEntity] has
        if (!graph.TryGet(collection.ElementTypeFullName, out var elementEntity) || elementEntity is null)
            return;

        var inverses = graph.InversesOf(owner, collection);
        if (inverses.Count > 0 && inverses.All(i => i.Inverse.Nav.IsCollection))
        {
            if (!graph.IsPerSubclass(owner, collection))
                EmitLinkUnlink(w, owner, collection, inverses.Select(i => i.Inverse).ToList(), "");
            else if (owner.IsAbstract)
                EmitAbstractLinkUnlink(w, owner, collection);
            else
                EmitLinkUnlink(w, owner, collection, new List<NavEnd>(), "virtual ");   // subclasses add their inverse
            return;
        }

        EmitAddRemove(w, collection, parameterName, ResolveSiblings(owner, collection, elementEntity, graph));
    }

    private static void EmitAddRemove(IndentedWriter w, NavigationField collection, string p, List<SiblingUpdate> siblings)
    {
        var methodBase = collection.PropertyName;
        var element = collection.ElementTypeFullName;

        // --- add: memory only; SaveChanges finds a new child in a tracked parent's set ---
        w.Line($"private void addTo{methodBase}({element} {p})");
        w.OpenBrace();
        w.Line($"{collection.FieldName}.Add({p});");
        foreach (var sibling in siblings)
            w.Line($"{p}.{sibling.AccessPropertyOnElement}?.{sibling.SiblingFieldName}.Add({p});");
        w.CloseBrace();
        w.Blank();

        // --- remove ---
        w.Line($"private void removeFrom{methodBase}({element} {p})");
        w.OpenBrace();
        w.Line($"{collection.FieldName}.Remove({p});");
        foreach (var sibling in siblings)
            w.Line($"{p}.{sibling.AccessPropertyOnElement}?.{sibling.SiblingFieldName}.Remove({p});");
        w.Line("// the child's own context: null for a child never tracked (nothing to delete);");
        w.Line("// a referenced child is refused at SaveChanges (Restrict)");
        w.Line($"{p}._context?.Remove({p});");
        w.CloseBrace();
    }

    /// <summary>
    /// The override of a per-subclass link/unlink declared on <paramref name="declaring"/>, written into a subclass:
    /// the same bodies, keeping <paramref name="inverse"/> (this subclass's inverse set, or none) in step.
    /// </summary>
    public static void EmitLinkUnlinkOverride(IndentedWriter w, EntityModel declaring, NavigationField collection, NavEnd? inverse) =>
        EmitLinkUnlink(w, declaring, collection, inverse is { } i ? new List<NavEnd> { i } : new List<NavEnd>(), "override ");

    // a base entity's derived types may call them (e.g. ScheduleTimeSlot.TeachingStuff) and override them
    private static string LinkAccess(EntityModel declaring) => declaring.IsSealed ? "private" : "private protected";

    private static void EmitAbstractLinkUnlink(IndentedWriter w, EntityModel owner, NavigationField collection)
    {
        var p = ToCamelCase(collection.ElementTypeShortName);
        var access = LinkAccess(owner);
        w.Line("// each subclass overrides them: its inverse collection is typed per subclass");
        w.Line("/// <summary>Links the pair in memory; SaveChanges inserts the join row.</summary>");
        w.Line("/// <returns>false if the pair is already linked in memory.</returns>");
        w.Line($"{access} abstract bool link{collection.PropertyName}({collection.ElementTypeFullName} {p});");
        w.Line("/// <summary>Unlinks the pair in memory, loading it first when needed; SaveChanges deletes the join row.</summary>");
        w.Line("/// <returns>false if not linked.</returns>");
        w.Line($"{access} abstract Task<bool> unlink{collection.PropertyName}Async({collection.ElementTypeFullName} {p});");
    }

    private static void EmitLinkUnlink(IndentedWriter w, EntityModel declaring, NavigationField collection,
        List<NavEnd> inverses, string modifier)
    {
        var name = collection.PropertyName;
        var element = collection.ElementTypeFullName;
        var set = collection.FieldName;
        var p = ToCamelCase(collection.ElementTypeShortName);
        var access = LinkAccess(declaring);

        // --- link: memory only ---
        w.Line("/// <summary>Links the pair in memory; SaveChanges inserts the join row.");
        w.Line("/// A pair linked in the database but not loaded is refused by the join table's primary key at SaveChanges.</summary>");
        w.Line("/// <returns>false if the pair is already linked in memory.</returns>");
        w.Line($"{access} {modifier}bool link{name}({element} {p})");
        w.OpenBrace();
        w.Line($"if (!{set}.Add({p})) return false;");
        InverseEmitter.Emit(w, inverses, p, "Add");
        w.Line("return true;");
        w.CloseBrace();
        w.Blank();

        // --- unlink: memory only; a pair that may be in the database is loaded first ---
        w.Line("/// <summary>Unlinks the pair in memory; SaveChanges deletes the join row.");
        w.Line("/// A pair not in memory is loaded first (one query), unless memory rules it out:");
        w.Line("/// the set is loaded, or an end was never saved.</summary>");
        w.Line("/// <returns>false if not linked.</returns>");
        w.Line($"{access} {modifier}async Task<bool> unlink{name}Async({element} {p})");
        w.OpenBrace();
        w.Line("// load just this pair: tracks the join row, and fix-up adds the pair to both sets");
        w.Line($"if (!_is{name}Loaded && !{set}.Contains({p}) && _context is {{ }} ctx && {p}._context is not null)");
        w.Line($"    await ctx.Entry(this).Collection(e => e.{name}).Query().Where(x => x == {p}).LoadAsync();");
        w.Line($"if (!{set}.Remove({p})) return false;");
        InverseEmitter.Emit(w, inverses, p, "Remove");
        w.Line("return true;");
        w.CloseBrace();
    }

    /// <summary>
    /// Every mirror-update we must apply when the caller adds/removes from <paramref name="collection"/>:
    /// for each reference navigation of the element (its own or inherited), the paired inverse collection on
    /// the referenced entity, except <paramref name="collection"/> itself. Pairing follows
    /// <see cref="EntityGraph.FindInverse"/>; an unpaired reference has no mirror.
    /// The mirror is reached through the raw <c>…IfLoaded</c> accessor, so it is updated only when the
    /// referenced entity is in memory and never lazy-loads.
    /// </summary>
    internal static List<SiblingUpdate> ResolveSiblings(
        EntityModel owner,
        NavigationField collection,
        EntityModel elementEntity,
        EntityGraph graph)
    {
        var updates = new List<SiblingUpdate>();

        foreach (var reference in graph.AllNavigations(elementEntity))
        {
            if (reference.Nav.IsCollection) continue;
            if (graph.FindInverse(elementEntity, reference.Nav) is not { } inverse) continue;
            if (!inverse.Nav.IsCollection || ReferenceEquals(inverse.Nav, collection)) continue;

            updates.Add(new SiblingUpdate(
                AccessPropertyOnElement: reference.Nav.PropertyName + "IfLoaded",
                SiblingFieldName: inverse.Nav.FieldName,
                Parent: inverse.Owner));
        }

        return updates;
    }

    private static string ToCamelCase(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    internal readonly struct SiblingUpdate
    {
        public SiblingUpdate(string AccessPropertyOnElement, string SiblingFieldName, EntityModel Parent)
        {
            this.AccessPropertyOnElement = AccessPropertyOnElement;
            this.SiblingFieldName = SiblingFieldName;
            this.Parent = Parent;
        }

        /// <summary>The entity declaring the mirror collection.</summary>
        public EntityModel Parent { get; }

        /// <summary>Raw accessor on the element that reaches the sibling parent, e.g. <c>RegistrarIfLoaded</c>.</summary>
        public string AccessPropertyOnElement { get; }

        /// <summary>Backing field name of the mirror collection on the sibling parent.</summary>
        public string SiblingFieldName { get; }
    }
}
