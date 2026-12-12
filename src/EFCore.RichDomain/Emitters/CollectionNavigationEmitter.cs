using EFCore.RichDomain.Model;

namespace EFCore.RichDomain.Emitters;

/// <summary>
/// Emits collection navigation members: the read-only property (with the field's attributes copied)
/// and the async loader.
/// <para>
/// Loads go through EF Core's own collection loading and trust its identity map: a query never replaces or
/// re-places a tracked object, and fix-up adds only rows new to the context, so in-memory removals, moves and
/// unlinks survive later loads. There is no manual merge and no state check: <c>_context</c> is null for an
/// untracked new owner, and a tracked new owner's query finds nothing.
/// </para>
/// </summary>
internal static class CollectionNavigationEmitter
{
    /// <param name="flagForSubclasses">The subclasses override this navigation's unlink, which reads the loaded flag.</param>
    public static void Emit(IndentedWriter w, NavigationField field, bool flagForSubclasses)
    {
        var element = field.ElementTypeFullName;
        var prop = field.PropertyName;
        var loader = $"Load{prop}Async";
        var backing = field.FieldName;
        var loaded = $"_is{prop}Loaded";

        w.Line($"{(flagForSubclasses ? "private protected" : "private")} bool {loaded}=false;");

        foreach (var attribute in field.PropertyAttributes)
            w.Line(attribute);
        w.Line($"public IReadOnlyCollection<{element}> {prop}");
        w.OpenBrace();
        w.Line("get");
        w.OpenBrace();
        w.Line($"if (!{loaded} && _context is {{ }} context)");
        w.OpenBrace();
        w.Line($"var collectionEntry = context.Entry(this).Collection(e => e.{prop});");
        w.Line("// EF's load fills both sides (join rows too) and skips rows it already tracks");
        w.Line("if (!collectionEntry.IsLoaded)");
        w.Line("    collectionEntry.Load();");
        w.Line($"{loaded} = true;");
        w.CloseBrace();
        w.Line($"return {backing};");
        w.CloseBrace();
        w.CloseBrace();
        w.Blank();
        w.Line($"public async Task<IReadOnlyCollection<{element}>> {loader}(Func<IQueryable<{element}>, IQueryable<{element}>>? subQuery = null)");
        w.OpenBrace();
        w.Line($"bool zeroInitialElements = {backing}.Count == 0;");
        w.Line($"if (!{loaded} && _context is {{ }} context)");
        w.OpenBrace();
        w.Line($"var collectionEntry = context.Entry(this).Collection(e => e.{prop});");
        w.Line("if (collectionEntry.IsLoaded)");
        w.Line("    // already filled by EF (Include or Load): the backing set holds every row");
        w.Line($"    {loaded} = true;");
        w.Line("else if (subQuery == null)");
        w.OpenBrace();
        w.Line("// EF's load fills both sides (join rows too) and skips rows it already tracks");
        w.Line("await collectionEntry.LoadAsync();");
        w.Line($"{loaded} = true;");
        w.CloseBrace();
        w.Line("else");
        w.Line("    // a filtered load does not complete the set, so it is not marked loaded");
        w.Line("    await subQuery(collectionEntry.Query()).LoadAsync();");
        w.CloseBrace();
        w.Line("// the sub query is applied last, over the union of database rows and in-memory items");
        w.Line($"return subQuery == null || zeroInitialElements ? {backing} : subQuery({backing}.AsQueryable()).ToList();");
        w.CloseBrace();
    }
}
