using EFCore.RichDomain.Model;

namespace EFCore.RichDomain.Emitters;

/// <summary>
/// Emits the DbContext-injection constructor used by EF Core when it materializes the entity.
/// <list type="bullet">
///   <item>Root entity (no <c>[ModelEntity]</c> base): declares the internal <c>_context</c> field, which
///   EF binds to the constructor's DbContext parameter and sets; every generated member reads it.</item>
///   <item>Derived entity: chains to the base constructor so base-class navigations get the context too,
///   and declares nothing else.</item>
/// </list>
/// </summary>
internal static class DbContextCtorEmitter
{
    public static void Emit(IndentedWriter w, EntityModel entity)
    {
        var ctorAccess = entity.IsSealed ? "private" : "protected";

        if (entity.HasModelEntityBase)
        {
            w.Line($"{ctorAccess} {entity.ClassName}(DbContext context) : base(context)");
            w.OpenBrace();
            w.CloseBrace();
            return;
        }

        w.Line($"{ctorAccess} {entity.ClassName}(DbContext context)");
        w.OpenBrace();
        w.Line("_context = context;");
        w.CloseBrace();
        w.Blank();
        w.Line("/// <summary>");
        w.Line("/// The DbContext that loaded or tracks this entity; null for an entity created in code and not yet tracked.");
        w.Line("/// Written only by EF Core: it binds the constructor's DbContext parameter to this field as a service property,");
        w.Line("/// and sets it when it materializes the entity or starts tracking it.");
        w.Line("/// </summary>");
        w.Line("internal DbContext? _context;");
    }
}
