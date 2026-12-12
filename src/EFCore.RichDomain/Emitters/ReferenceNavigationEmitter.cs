using System.Collections.Generic;
using System.Linq;
using EFCore.RichDomain.Model;

namespace EFCore.RichDomain.Emitters;

/// <summary>
/// Emits single-reference navigation members:
/// <code>
/// [copied field attributes]
/// public T Prop { get { /* sync load when not yet loaded */ } {field accessibility} set { /* keep the inverse in step */ } }
/// public async Task&lt;T&gt; LoadPropAsync(Func&lt;IQueryable&lt;T&gt;,IQueryable&lt;T&gt;&gt;? includes = null) { ... }
/// </code>
/// A nullable field (<c>T? _x</c>) produces a nullable property that loads with FirstOrDefault.
/// <para>
/// The setter first writes the foreign-key fields (<see cref="ForeignKeyPropertyEmitter"/>), then keeps the inverse in
/// step. EF Core writes the backing fields directly and never runs this logic. By the inverse:
/// </para>
/// <list type="bullet">
///   <item>A collection (many-to-one): unhook from the old parent's set, hook into the new one's.</item>
///   <item>A collection typed per subclass (<see cref="EntityGraph.IsPerSubclass"/>, e.g. <c>TakenCourseBase.Registrar</c>):
///   the property stays in the base, which calls <c>On{Prop}Changed(old, value)</c>; each subclass overrides that hook
///   with its typed set (<see cref="EmitOverride"/>). Abstract in an abstract base, virtual and empty otherwise.</item>
///   <item>A reference (one-to-one, <see cref="EntityGraph.OneToOne(EntityModel, NavigationField)"/>): all sync logic
///   is in the owner's setter. The dependent's setter writes its key, leaves its old owner and hands over to the new
///   owner's setter. The owner's setter first reads its own getter, which loads the current dependent when it isn't
///   loaded, so EF sees a replaced dependent as an orphan (deleted with <c>[DeleteOrphans]</c>).</item>
/// </list>
/// An identifying reference (every FK column is part of the primary key) gets an <c>init</c> accessor instead, so it
/// cannot change after construction.
/// </summary>
internal static class ReferenceNavigationEmitter
{
    private const string ClientCascadeAttribute =
        "[global::Microsoft.EntityFrameworkCore.DeleteBehavior(global::Microsoft.EntityFrameworkCore.DeleteBehavior.ClientCascade)]";

    public static void Emit(IndentedWriter w, NavigationField field, EntityModel entity, EntityGraph graph)
    {
        var type = field.ElementTypeFullName;
        var propType = field.IsNullable ? type + "?" : type;
        var first = field.IsNullable ? "FirstOrDefault" : "First";
        var bang = field.IsNullable ? string.Empty : "!";
        var prop = field.PropertyName;
        var backing = field.FieldName;
        var loaded = $"_is{prop}Loaded";
        var perSubclass = graph.IsPerSubclass(entity, field);

        // a one-to-one owner's flag is written by its dependent's setter too (a value it clears is final, not lazy-loaded)
        var flagAccess = graph.OneToOne(entity, field) == OneToOneRole.Principal ? "internal" : "private";
        w.Line($"{flagAccess} bool {loaded}=false;");
        w.Line("// the in-memory value, never loading: null when not loaded (or loaded as null)");
        w.Line($"internal {type}? {prop}IfLoaded => {backing};");

        EmitProperty(w, field, entity, graph);
        if (perSubclass)
        {
            w.Line("// each subclass keeps its own inverse collection in step: the collection is typed per subclass");
            w.Line(entity.IsAbstract
                ? $"private protected abstract void On{prop}Changed({type}? old, {type}? value);"
                : $"private protected virtual void On{prop}Changed({type}? old, {type}? value) {{ }}");
        }
        w.Blank();

        w.Line($"public async Task<{propType}> Load{prop}Async(Func<IQueryable<{type}>, IQueryable<{type}>>? includes = null)");
        w.OpenBrace();
        w.Line($"if (!{loaded} && {backing} == null && _context is {{ }} context)");
        w.OpenBrace();
        w.Line($"var referenceEntry = context.Entry(this).Reference(e => e.{prop});");
        w.Line("// already filled by EF (Include or Load), possibly with null");
        w.Line("if (!referenceEntry.IsLoaded)");
        w.OpenBrace();
        w.Line("var query = referenceEntry.Query();");
        w.Line("if (includes != null)");
        w.Line("    query = includes(query);");
        w.Line($"{backing} = await query.{first}Async();");
        w.CloseBrace();
        w.Line($"{loaded} = true;");
        w.CloseBrace();
        w.Line($"return {backing}{bang};");
        w.CloseBrace();
    }

    /// <summary>
    /// The override, written into a subclass, of the hook of a per-subclass reference declared on
    /// <paramref name="declaring"/>: it keeps <paramref name="inverse"/> (this subclass's typed set, or none) in step.
    /// </summary>
    public static void EmitOverride(IndentedWriter w, NavigationField field, EntityModel declaring, NavEnd? inverse, EntityGraph graph)
    {
        var type = field.ElementTypeFullName;
        w.Line($"private protected override void On{field.PropertyName}Changed({type}? old, {type}? value)");
        w.OpenBrace();
        if (inverse is { } i)
        {
            InverseEmitter.Emit(w, new[] { i }, "old?", "Remove");
            InverseEmitter.Emit(w, new[] { i }, "value?", "Add");
        }
        else
            w.Line($"// this subclass has no inverse collection of {declaring.ClassName}.{field.PropertyName}");
        w.CloseBrace();
    }

    private static string Accessor(NavigationField field, EntityModel declaring, EntityGraph graph) =>
        ForeignKeyPropertyEmitter.CarriesForeignKey(declaring, field, graph) && IsIdentifying(field, declaring) ? "init" : "set";

    /// <summary>
    /// The property: copied attributes, the lazy-loading getter, and the setter (or init). The setter first writes the
    /// foreign-key fields (<see cref="ForeignKeyPropertyEmitter.Writes"/>), before the early return for an unchanged
    /// reference: a never-loaded optional reference assigned null is "unchanged" (null, null), yet its stored key must
    /// become null.
    /// </summary>
    private static void EmitProperty(IndentedWriter w, NavigationField field, EntityModel declaring, EntityGraph graph)
    {
        var type = field.ElementTypeFullName;
        var propType = field.IsNullable ? type + "?" : type;
        var bang = field.IsNullable ? string.Empty : "!";
        var first = field.IsNullable ? "FirstOrDefault" : "First";
        var prop = field.PropertyName;
        var backing = field.FieldName;
        var loaded = $"_is{prop}Loaded";
        var role = graph.OneToOne(declaring, field, out var oneToOneInverse);
        var perSubclass = graph.IsPerSubclass(declaring, field);
        var inverses = perSubclass || role != OneToOneRole.None
            ? new List<NavEnd>()
            : graph.SetterInverses(declaring, field).Select(i => i.Inverse).ToList();

        foreach (var attribute in field.PropertyAttributes)
            w.Line(attribute);
        if (ForeignKeyPropertyEmitter.CarriesForeignKey(declaring, field, graph) && ImplicitColumnsNeedNaming(field))
        {
            // EF names a shadow key column without repeating the navigation's name (Course + CourseId -> CourseId), but
            // binds an existing property only as {navigation}{key} (CourseCourseId): name the generated properties
            w.Line($"[System.ComponentModel.DataAnnotations.Schema.ForeignKey(\"{string.Join(",", field.EfForeignKeyColumns)}\")]");
        }
        if (field.HasDeleteOrphans && role == OneToOneRole.Dependent)
        {
            w.Line("// [DeleteOrphans]: EF deletes a dependent its owner replaced, at SaveChanges with DeleteOrphansTiming.OnSaveChanges");
            w.Line(ClientCascadeAttribute);
        }
        if (role == OneToOneRole.Principal)
        {
            w.Line("/// <remarks>");
            w.Line($"/// Assigning first loads the current {oneToOneInverse.Owner.ClassName} synchronously when it isn't loaded (no query after");
            w.Line($"/// <c>Load{prop}Async()</c> or an <c>Include</c>). A replaced {oneToOneInverse.Owner.ClassName} becomes an orphan for EF Core:");
            w.Line("/// deleted at SaveChanges under [DeleteOrphans], refused (\"association severed\") under Restrict.");
            w.Line("/// </remarks>");
        }
        w.Line($"public {propType} {prop}");
        w.OpenBrace();
        w.Line("get");
        w.OpenBrace();
        w.Line("// _context is null while the entity is untracked (new, not added): there is no row to load from");
        w.Line($"if (!{loaded} && {backing} == null && _context is {{ }} context)");
        w.OpenBrace();
        w.Line($"var referenceEntry = context.Entry(this).Reference(e => e.{prop});");
        w.Line("// already filled by EF (Include or Load), possibly with null");
        w.Line("if (!referenceEntry.IsLoaded)");
        w.Line($"    {backing} = referenceEntry.Query().{first}();");
        w.Line($"{loaded} = true;");
        w.CloseBrace();
        w.Line($"return {backing}{bang};");
        w.CloseBrace();

        w.Line("// EF Core discovers a reference navigation only if the property has a setter; it writes the field directly.");
        w.Line("// An assigned value (including null) is final: it must not be replaced by a later lazy load.");
        var value = field.IsNullable ? "value?" : "value";   // a non-nullable reference is never assigned null
        if (Accessor(field, declaring, graph) == "init")
        {
            w.Line("// identifying reference (its FK is part of the primary key): set once, at construction");
            w.Line($"{field.SetterModifier}init");
            w.OpenBrace();
            foreach (var line in ForeignKeyPropertyEmitter.Writes(field, declaring, graph, isInit: true))
                w.Line(line);
            w.Line($"{backing} = value;");
            w.Line($"{loaded} = true;");
            InverseEmitter.Emit(w, inverses, value, "Add");
            if (perSubclass)
                w.Line($"On{prop}Changed(null, value);");
            if (role == OneToOneRole.Dependent)
                EmitHandOverToOwner(w, field, oneToOneInverse);
            w.CloseBrace();
            w.CloseBrace();
            return;
        }

        w.Line($"{field.SetterModifier}set");
        w.OpenBrace();
        if (role == OneToOneRole.Principal)
        {
            // the owner's side of a one-to-one: no foreign key here; the dependent's setter writes it
            w.Line($"// loads the current {oneToOneInverse.Owner.ClassName} first (sync, once) when it isn't loaded: EF then sees the replaced one as an orphan");
            w.Line($"var current = {prop};");
            w.Line("if (ReferenceEquals(current, value))");
            w.Line("    return;");
            w.Line($"{backing} = value;");
            w.Line($"{loaded} = true;");
            w.Line($"// the dependent writes its key and leaves its old owner; it returns early when it already points here");
            w.Line($"if (value is not null)");
            w.Line($"    value.{oneToOneInverse.Nav.PropertyName} = this;");
            w.CloseBrace();
            w.CloseBrace();
            return;
        }

        var writes = ForeignKeyPropertyEmitter.Writes(field, declaring, graph, isInit: false);
        if (writes.Count > 0)
        {
            w.Line("// first, even for an unchanged reference: the foreign-key field follows the reference");
            foreach (var line in writes)
                w.Line(line);
        }
        if (inverses.Count > 0 || perSubclass || role == OneToOneRole.Dependent)
        {
            w.Line($"if (ReferenceEquals({backing}, value))");
            w.OpenBrace();
            w.Line($"{loaded} = true;");
            w.Line("return;");
            w.CloseBrace();
            InverseEmitter.Emit(w, inverses, backing + "?", "Remove");
            InverseEmitter.Emit(w, inverses, value, "Add");
            if (perSubclass)
                w.Line($"On{prop}Changed({backing}, value);");
            if (role == OneToOneRole.Dependent)
            {
                var ownerField = oneToOneInverse.Nav.FieldName;
                w.Line("// leaving its old owner: its cleared reference is final, so its getter must not reload it");
                w.Line($"if ({backing} is {{ }} oldOwner && ReferenceEquals(oldOwner.{ownerField}, this))");
                w.OpenBrace();
                w.Line($"oldOwner.{ownerField} = null!;");
                w.Line($"oldOwner._is{oneToOneInverse.Nav.PropertyName}Loaded = true;");
                w.CloseBrace();
            }
        }
        w.Line($"{backing} = value;");
        w.Line($"{loaded} = true;");
        if (role == OneToOneRole.Dependent)
            EmitHandOverToOwner(w, field, oneToOneInverse);
        w.CloseBrace();
        w.CloseBrace();
    }

    /// <summary>
    /// The dependent's last step: the new owner's setter takes it (and its current dependent becomes an orphan). The
    /// backing field is already written, so the owner's call back to this setter returns early.
    /// </summary>
    private static void EmitHandOverToOwner(IndentedWriter w, NavigationField field, NavEnd owner)
    {
        w.Line("// the owner's setter keeps its side in step and loads its current dependent, which becomes an orphan");
        if (field.IsNullable)
        {
            w.Line("if (value is not null)");
            w.Line($"    value.{owner.Nav.PropertyName} = this;");
        }
        else
            w.Line($"value.{owner.Nav.PropertyName} = this;");
    }

    /// <summary>
    /// A reference without <c>[ForeignKey]</c> whose column names are not all <c>{navigation}{key}</c>: EF Core would not
    /// bind its generated foreign-key properties by convention, and would add shadow columns (<c>CourseId1</c>).
    /// </summary>
    private static bool ImplicitColumnsNeedNaming(NavigationField field) =>
        !field.HasExplicitForeignKey
        && field.EfForeignKeyColumns.Length == field.PrincipalKeyColumns.Length
        && field.EfForeignKeyColumns.Where((column, i) => column != field.PropertyName + field.PrincipalKeyColumns[i]).Any();

    /// <summary>Every FK column of the reference is a primary-key column of the entity.</summary>
    private static bool IsIdentifying(NavigationField field, EntityModel entity) =>
        field.EfForeignKeyColumns.Length > 0
        && field.EfForeignKeyColumns.All(c => entity.PrimaryKeyColumns.Contains(c));
}
