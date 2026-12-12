using System;
using System.Collections.Generic;
using System.Linq;
using EFCore.RichDomain.Model;

namespace EFCore.RichDomain.Emitters;

/// <summary>One generated foreign-key property: a column and the references that carry it.</summary>
internal sealed class ForeignKeyProperty
{
    public ForeignKeyProperty(string column, string type)
    {
        Column = column;
        Type = type;
    }

    /// <summary>The FK column, which is also the property's name, e.g. <c>DeanId</c>.</summary>
    public string Column { get; }

    /// <summary>The key's CLR type, without nullability, e.g. <c>int</c>.</summary>
    public string Type { get; }

    /// <summary>True when every reference carrying the column is optional: the property is nullable.</summary>
    public bool Optional { get; set; } = true;

    /// <summary>
    /// True when a setter outside the declaring class writes the field: a derived entity's own reference that carries
    /// the inherited column. (A per-subclass reference is written by the base's setter since 1.0.15.)
    /// </summary>
    public bool WrittenBySubclass { get; set; }

    /// <summary>The references carrying the column, with the column's position in each one's key.</summary>
    public List<(NavigationField Nav, int Index)> Sources { get; } = new();

    public string FieldName => "_" + char.ToLowerInvariant(Column[0]) + Column.Substring(1);

    public string PropertyType => Optional ? Type + "?" : Type;
}

/// <summary>
/// Emits, for each foreign-key column of the entity's own generated reference navigations, a mapped property with
/// a backing field:
/// <code>
/// private int? _deanId;
/// public int? DeanId { get => _deanId; private set => _deanId = value; }
/// </code>
/// EF Core binds the property to the column by name and reads and writes <c>_deanId</c> directly (field access).
/// The navigation's generated setter writes the field too (<see cref="Writes"/>), so it always holds the current key:
/// the value EF loaded, the key of the last assigned reference, or the key EF propagates at SaveChanges. The setter
/// is private: only the navigation changes the relationship (DDD006 reports hand-written writes).
/// </summary>
internal static class ForeignKeyPropertyEmitter
{
    /// <summary>
    /// The properties to generate on <paramref name="entity"/>, and the columns skipped with the reason
    /// (reported as DDD007).
    /// </summary>
    public static (List<ForeignKeyProperty> Properties, List<(NavigationField Nav, string Column, string Reason)> Skipped)
        Plan(EntityModel entity, EntityGraph graph) => Plan(entity, graph, new HashSet<string>(StringComparer.Ordinal));

    private static (List<ForeignKeyProperty> Properties, List<(NavigationField Nav, string Column, string Reason)> Skipped)
        Plan(EntityModel entity, EntityGraph graph, HashSet<string> visiting)
    {
        var properties = new List<ForeignKeyProperty>();
        var skipped = new List<(NavigationField, string, string)>();
        if (!visiting.Add(entity.FullName))
            return (properties, skipped);

        // properties a base entity generates are inherited; a second one would hide it
        var inherited = new HashSet<string>(graph.SelfAndBases(entity).Skip(1)
            .SelectMany(b => Plan(b, graph, visiting).Properties.Select(p => p.Column)), StringComparer.Ordinal);

        foreach (var nav in entity.Navigations)
        {
            if (!CarriesForeignKey(entity, nav, graph)) continue;
            var columns = nav.EfForeignKeyColumns;
            if (columns.Length != nav.PrincipalKeyColumns.Length)
            {
                skipped.Add((nav, string.Join(",", columns),
                    $"it has {columns.Length} foreign-key column(s) but '{nav.ElementTypeShortName}' has a {nav.PrincipalKeyColumns.Length}-column key"));
                continue;
            }

            for (var i = 0; i < columns.Length; i++)
            {
                var column = columns[i];
                if (inherited.Contains(column)) continue;            // a base already generates it
                if (entity.MemberNames.Contains(column))
                {
                    skipped.Add((nav, column, $"the class already declares '{column}', which the setter of '{nav.PropertyName}' does not keep in step"));
                    continue;
                }
                var fieldName = "_" + char.ToLowerInvariant(column[0]) + column.Substring(1);
                if (entity.MemberNames.Contains(fieldName))
                {
                    skipped.Add((nav, column, $"the class already declares a member named '{fieldName}'"));
                    continue;
                }
                if (!HasPrincipalPart(nav, i, graph, visiting))
                {
                    skipped.Add((nav, column, $"'{nav.ElementTypeShortName}' has no property for its key part '{nav.PrincipalKeyColumns[i]}'"));
                    continue;
                }

                var property = properties.FirstOrDefault(p => p.Column == column);
                if (property is null)
                    properties.Add(property = new ForeignKeyProperty(column, KeyType(nav, i, graph, 0)));
                property.Sources.Add((nav, i));
                if (!nav.IsNullable) property.Optional = false;
            }
        }

        // a derived entity's own reference carrying one of these columns writes the field from the subclass
        foreach (var derived in graph.Entities.Values)
        {
            if (ReferenceEquals(derived, entity) || !graph.SelfAndBases(derived).Skip(1).Contains(entity)) continue;
            foreach (var nav in derived.Navigations.Where(n => CarriesForeignKey(derived, n, graph)))
                foreach (var property in properties.Where(p => nav.EfForeignKeyColumns.Contains(p.Column)))
                    property.WrittenBySubclass = true;
        }

        visiting.Remove(entity.FullName);
        return (properties, skipped);
    }

    /// <summary>
    /// Whether the reference <paramref name="nav"/> has foreign-key columns on <paramref name="entity"/>: not a
    /// collection, not an owned type (stored in the owner's row), not a suspected alternate key (DDD009, nothing is
    /// generated), and not the owner's side of a one-to-one (the dependent holds the key).
    /// </summary>
    public static bool CarriesForeignKey(EntityModel entity, NavigationField nav, EntityGraph graph) =>
        !nav.IsCollection && !nav.TargetIsOwned && nav.AlternateKeyProperty is null
        && graph.OneToOne(entity, nav) != OneToOneRole.Principal;

    public static void Emit(IndentedWriter w, EntityModel entity, EntityGraph graph)
    {
        foreach (var property in Plan(entity, graph).Properties)
        {
            w.Blank();
            var navs = string.Join(" or ", property.Sources.Select(s => $"<c>{s.Nav.PropertyName}</c>"));
            w.Line($"{(property.WrittenBySubclass ? "private protected" : "private")} {property.PropertyType} {property.FieldName};");
            w.Line("/// <summary>");
            w.Line($"/// The <c>{property.Column}</c> foreign key. Changed only through {navs}, whose setter writes it; EF Core also");
            w.Line("/// writes it when it loads the row and when SaveChanges propagates a generated key.");
            w.Line("/// </summary>");
            w.Line($"public {property.PropertyType} {property.Column} {{ get => {property.FieldName}; private set => {property.FieldName} = value; }}");
        }
    }

    /// <summary>
    /// The statements a setter (or <c>init</c>) of <paramref name="nav"/>, declared on <paramref name="declaring"/>,
    /// runs to keep the foreign-key fields in step with <c>value</c>. A plain setter never writes a primary-key column
    /// (EF refuses key changes); an optional reference assigned null clears only the nullable columns.
    /// </summary>
    public static List<string> Writes(NavigationField nav, EntityModel declaring, EntityGraph graph, bool isInit)
    {
        var lines = new List<string>();
        var columns = nav.EfForeignKeyColumns;
        if (!CarriesForeignKey(declaring, nav, graph) || columns.Length != nav.PrincipalKeyColumns.Length) return lines;

        for (var i = 0; i < columns.Length; i++)
        {
            var column = columns[i];
            if (!isInit && declaring.PrimaryKeyColumns.Contains(column)) continue;
            var property = graph.SelfAndBases(declaring)
                .SelectMany(t => Plan(t, graph).Properties)
                .FirstOrDefault(p => p.Column == column);
            if (property is null) continue;                          // skipped (DDD007): nothing to write

            var keyColumn = nav.PrincipalKeyColumns[i];
            var partOptional = PrincipalPartOptional(nav, i, graph);
            if (!nav.IsNullable)
                lines.Add($"{property.FieldName} = value.{keyColumn}{(partOptional && !property.Optional ? " ?? default" : "")};");
            else if (property.Optional)
                lines.Add($"{property.FieldName} = value?.{keyColumn};");
            else
                // the column is required elsewhere (shared, or a key): a null reference leaves it as it is
                lines.Add($"if (value is not null) {property.FieldName} = value.{keyColumn}{(partOptional ? " ?? default" : "")};");
        }
        return lines;
    }

    /// <summary>Whether key part <paramref name="index"/> of the referenced entity is readable as a property.</summary>
    private static bool HasPrincipalPart(NavigationField nav, int index, EntityGraph graph, HashSet<string> visiting)
    {
        if (nav.PrincipalKeyClrTypes[index] != null) return true;
        if (!graph.TryGet(nav.ElementTypeFullName, out var principal) || principal is null) return false;
        var keyColumn = nav.PrincipalKeyColumns[index];
        // a reference to an entity being planned (e.g. LevelCourse.OtherSemesterCourse, a self-reference): its own
        // references show whether it generates the key column
        if (graph.SelfAndBases(principal).Any(t => visiting.Contains(t.FullName)))
            return graph.AllNavigations(principal).Any(end => CarriesForeignKey(end.Owner, end.Nav, graph)
                && end.Nav.EfForeignKeyColumns.Length == end.Nav.PrincipalKeyColumns.Length
                && end.Nav.EfForeignKeyColumns.Contains(keyColumn));
        return graph.SelfAndBases(principal)
            .SelectMany(t => Plan(t, graph, visiting).Properties)
            .Any(p => p.Column == keyColumn);
    }

    /// <summary>Whether key part <paramref name="index"/> of the referenced entity is a nullable generated property.</summary>
    private static bool PrincipalPartOptional(NavigationField nav, int index, EntityGraph graph)
    {
        if (nav.PrincipalKeyClrTypes[index] != null) return false;
        if (!graph.TryGet(nav.ElementTypeFullName, out var principal) || principal is null) return false;
        var keyColumn = nav.PrincipalKeyColumns[index];
        return graph.SelfAndBases(principal)
            .SelectMany(t => Plan(t, graph).Properties)
            .FirstOrDefault(p => p.Column == keyColumn)?.Optional ?? false;
    }

    /// <summary>
    /// The CLR type of key part <paramref name="index"/> of the entity <paramref name="nav"/> references: its property's
    /// type, or, for a key column generated there, the type of the key that column refers to in turn. <c>int</c> when unknown.
    /// </summary>
    private static string KeyType(NavigationField nav, int index, EntityGraph graph, int depth)
    {
        if (nav.PrincipalKeyClrTypes[index] is { } type) return type;
        if (depth > 16 || !graph.TryGet(nav.ElementTypeFullName, out var principal) || principal is null) return "int";

        var keyColumn = nav.PrincipalKeyColumns[index];
        foreach (var end in graph.AllNavigations(principal))
        {
            if (end.Nav.IsCollection) continue;
            var position = end.Nav.EfForeignKeyColumns.IndexOf(keyColumn);
            if (position >= 0 && position < end.Nav.PrincipalKeyColumns.Length)
                return KeyType(end.Nav, position, graph, depth + 1);
        }
        return "int";
    }
}
