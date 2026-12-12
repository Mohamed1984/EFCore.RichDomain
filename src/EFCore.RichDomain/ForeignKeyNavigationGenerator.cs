using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using EFCore.RichDomain.Diagnostics;
using EFCore.RichDomain.Emitters;
using EFCore.RichDomain.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace EFCore.RichDomain;

/// <summary>
/// Incremental generator driven by <c>[ModelEntity]</c>.
/// For each discovered class:
///   * extracts an <see cref="EntityModel"/> (<c>[GenerateNavigation]</c> fields, PK columns, constructor signatures),
///   * feeds them into an <see cref="EntityGraph"/>,
///   * runs DDD001..DDD005 and DDD007..DDD010 validation (DDD006 is <see cref="DirectWriteAnalyzer"/>),
///   * emits one <c>{Class}.g.cs</c> via the <see cref="Emitters"/> pipeline.
/// </summary>
[Generator]
public sealed class ForeignKeyNavigationGenerator : IIncrementalGenerator
{
    internal const string ModelEntityAttributeFullName =
        "EFCore.RichDomain.Annotations.ModelEntityAttribute";
    private const string GenerateAddRemoveAttributeFullName =
        "EFCore.RichDomain.Annotations.GenerateAddRemoveAttribute";
    internal const string GenerateNavigationAttributeFullName =
        "EFCore.RichDomain.Annotations.GenerateNavigationAttribute";
    private const string KeyAttributeFullName =
        "System.ComponentModel.DataAnnotations.KeyAttribute";
    private const string PrimaryKeyAttributeFullName =
        "Microsoft.EntityFrameworkCore.PrimaryKeyAttribute";
    private const string ForeignKeyAttributeFullName =
        "System.ComponentModel.DataAnnotations.Schema.ForeignKeyAttribute";
    private const string InversePropertyAttributeFullName =
        "System.ComponentModel.DataAnnotations.Schema.InversePropertyAttribute";
    private const string OwnedAttributeFullName =
        "Microsoft.EntityFrameworkCore.OwnedAttribute";
    internal const string DeleteOrphansAttributeFullName =
        "EFCore.RichDomain.Annotations.DeleteOrphansAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var entities = context.SyntaxProvider.ForAttributeWithMetadataName(
                ModelEntityAttributeFullName,
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, _) => ExtractEntity(ctx))
            .Where(static e => e is not null)
            .Select(static (e, _) => e!);

        var collected = entities.Collect();

        context.RegisterSourceOutput(collected, static (spc, items) =>
        {
            if (items.IsDefaultOrEmpty) return;

            var graph = EntityGraph.Build(items);

            Validate(spc, graph);

            foreach (var entity in graph.Entities.Values)
            {
                // Skip classes that have no navigations *and* no constructors to validate —
                // nothing to generate. ModelEntity without navigation fields is still legal (e.g. leaf entities).
                var source = ClassSourceBuilder.Build(entity, graph);
                var hint = string.IsNullOrEmpty(entity.Namespace)
                    ? $"{entity.ClassName}.g.cs"
                    : $"{entity.Namespace}.{entity.ClassName}.g.cs";
                spc.AddSource(hint, SourceText.From(source, Encoding.UTF8));
            }
        });
    }

    /// <summary>
    /// Build an <see cref="EntityModel"/> from the Roslyn view of a <c>[ModelEntity]</c> class.
    /// </summary>
    private static EntityModel? ExtractEntity(GeneratorAttributeSyntaxContext ctx) =>
        ctx.TargetSymbol is INamedTypeSymbol symbol && ctx.TargetNode is ClassDeclarationSyntax classSyntax
            ? ExtractEntity(symbol, classSyntax)
            : null;

    /// <summary>Also used by <see cref="DirectWriteAnalyzer"/>, which finds the same classes through the compilation.</summary>
    internal static EntityModel ExtractEntity(INamedTypeSymbol symbol, ClassDeclarationSyntax classSyntax)
    {

        var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } n
            ? n.ToDisplayString()
            : string.Empty;

        var primaryKey = DiscoverKey(symbol);
        var navigations = ExtractNavigations(symbol, classSyntax);
        var constructors = ExtractConstructors(symbol, classSyntax);

        return new EntityModel(
            fullName: symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                            .Replace("global::", string.Empty),
            @namespace: ns,
            className: symbol.Name,
            primaryKeyColumns: primaryKey,
            navigations: navigations,
            constructors: constructors,
            location: classSyntax.Identifier.GetLocation(),
            baseEntityFullName: FindModelEntityBase(symbol),
            isSealed: symbol.IsSealed,
            isAbstract: symbol.IsAbstract,
            memberNames: ExtractMemberNames(symbol));
    }

    /// <summary>Names of the members of the class and its base classes, <c>object</c> excluded.</summary>
    private static ImmutableHashSet<string> ExtractMemberNames(INamedTypeSymbol symbol)
    {
        var names = ImmutableHashSet.CreateBuilder<string>();
        for (var t = symbol; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
            foreach (var m in t.GetMembers())
                names.Add(m.Name);
        return names.ToImmutable();
    }

    /// <summary>
    /// The primary key of an entity type, as EF Core finds it: <c>[PrimaryKey]</c> or <c>[Key]</c> on the type or its
    /// nearest base that has one; else a property named <c>Id</c> or <c>{Type}Id</c> (case ignored) on the type or a
    /// base, as EF's key discovery convention does; else <c>Id</c> (a shadow key, reported by DDD007 where it matters).
    /// </summary>
    internal static ImmutableArray<string> DiscoverKey(INamedTypeSymbol type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (ExtractPrimaryKey(t) is { IsEmpty: false } keyed)
                return keyed;
        for (var t = type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
        {
            foreach (var name in new[] { "Id", t.Name + "Id" })
                for (var m = type; m is not null; m = m.BaseType)
                    if (m.GetMembers().OfType<IPropertySymbol>().FirstOrDefault(p =>
                            !p.IsStatic && string.Equals(p.Name, name, System.StringComparison.OrdinalIgnoreCase)) is { } property)
                        return ImmutableArray.Create(property.Name);
        }
        return ImmutableArray.Create("Id");
    }

    /// <summary>
    /// The primary key of a referenced entity (<see cref="DiscoverKey"/>). With each column, the CLR type of the
    /// property of that name, or null when the type has none (a shadow key column).
    /// </summary>
    private static (ImmutableArray<string> Columns, ImmutableArray<string?> ClrTypes) ExtractPrincipalKey(ITypeSymbol type)
    {
        var columns = type is INamedTypeSymbol named ? DiscoverKey(named) : ImmutableArray.Create("Id");

        var types = columns.Select(c =>
        {
            for (var t = type as INamedTypeSymbol; t is not null; t = t.BaseType)
                if (t.GetMembers(c).OfType<IPropertySymbol>().FirstOrDefault() is { } p)
                    return p.Type.ToDisplayString();
            return null;
        }).ToImmutableArray();
        return (columns, types);
    }

    /// <summary>Full name of the nearest base class that carries <c>[ModelEntity]</c>, or null.</summary>
    private static string? FindModelEntityBase(INamedTypeSymbol symbol)
    {
        for (var b = symbol.BaseType; b is not null; b = b.BaseType)
        {
            if (b.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ModelEntityAttributeFullName))
                return b.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty);
        }
        return null;
    }

    private static ImmutableArray<string> ExtractPrimaryKey(INamedTypeSymbol symbol)
    {
        foreach (var attr in symbol.GetAttributes())
        {
            if (attr.AttributeClass?.ToDisplayString() != PrimaryKeyAttributeFullName) continue;

            var cols = attr.ConstructorArguments
                .SelectMany(a => a.Kind == TypedConstantKind.Array
                    ? a.Values.Select(v => v.Value?.ToString() ?? string.Empty)
                    : new[] { a.Value?.ToString() ?? string.Empty })
                .Where(s => !string.IsNullOrEmpty(s))
                .ToImmutableArray();

            if (cols.Length > 0) return cols;
        }

        var keyed = symbol.GetMembers().OfType<IPropertySymbol>()
            .Where(p => p.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == KeyAttributeFullName))
            .Select(p => p.Name)
            .ToImmutableArray();

        return keyed;
    }

    private static ImmutableArray<NavigationField> ExtractNavigations(
        INamedTypeSymbol symbol,
        ClassDeclarationSyntax classSyntax)
    {
        var builder = ImmutableArray.CreateBuilder<NavigationField>();

        // Map field name -> syntax initializer (for DDD002 — inline non-null check).
        var initializerByField = new Dictionary<string, EqualsValueClauseSyntax?>();
        foreach (var fieldDecl in classSyntax.Members.OfType<FieldDeclarationSyntax>())
        {
            foreach (var variable in fieldDecl.Declaration.Variables)
                initializerByField[variable.Identifier.ValueText] = variable.Initializer;
        }

        foreach (var member in symbol.GetMembers())
        {
            if (member is not IFieldSymbol field) continue;

            var isNavigation = field.GetAttributes().Any(a =>
                a.AttributeClass?.ToDisplayString() == GenerateNavigationAttributeFullName);
            if (!isNavigation) continue;

            var (isCollection, elementType) = ResolveType(field.Type);
            var hasGenerateAddRemove = field.GetAttributes().Any(a =>
                a.AttributeClass?.ToDisplayString() == GenerateAddRemoveAttributeFullName);

            var inlineInitNonNull = false;
            if (initializerByField.TryGetValue(field.Name, out var init) && init is not null)
                inlineInitNonNull = !IsNullLiteral(init.Value);

            var principalKey = isCollection
                ? (Columns: ImmutableArray<string>.Empty, ClrTypes: ImmutableArray<string?>.Empty)
                : ExtractPrincipalKey(field.Type);
            var foreignKeyColumns = isCollection ? ImmutableArray<string>.Empty : ExtractForeignKeyColumns(field);
            var hasExplicitForeignKey = !isCollection && field.GetAttributes()
                .Any(a => a.AttributeClass?.ToDisplayString() == ForeignKeyAttributeFullName);

            builder.Add(new NavigationField(
                fieldName: field.Name,
                elementTypeFullName: elementType.FullName,
                elementTypeShortName: elementType.ShortName,
                isCollection: isCollection,
                hasGenerateAddRemove: hasGenerateAddRemove,
                isInlineInitializedToNonNull: inlineInitNonNull,
                accessibility: field.DeclaredAccessibility.ToString().ToLowerInvariant(),
                location: field.Locations.FirstOrDefault(),
                isNullable: !isCollection && field.Type.NullableAnnotation == NullableAnnotation.Annotated,
                setterModifier: ToAccessorModifier(field.DeclaredAccessibility),
                propertyAttributes: ExtractPropertyAttributes(field),
                inverseName: field.GetAttributes()
                    .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == InversePropertyAttributeFullName)
                    ?.ConstructorArguments.FirstOrDefault().Value as string,
                foreignKeyColumns: foreignKeyColumns,
                hasExplicitForeignKey: hasExplicitForeignKey,
                principalKeyColumns: principalKey.Columns,
                principalKeyClrTypes: principalKey.ClrTypes,
                targetIsOwned: !isCollection && field.Type.GetAttributes()
                    .Any(a => a.AttributeClass?.ToDisplayString() == OwnedAttributeFullName),
                alternateKeyProperty: hasExplicitForeignKey
                    ? FindAlternateKeyProperty(PropertyNameOf(field.Name), foreignKeyColumns, field.Type, principalKey.Columns)
                    : null,
                hasDeleteOrphans: field.GetAttributes()
                    .Any(a => a.AttributeClass?.ToDisplayString() == DeleteOrphansAttributeFullName)));
        }

        return builder.ToImmutable();
    }

    private static string PropertyNameOf(string fieldName)
    {
        var trimmed = fieldName.TrimStart('_');
        return trimmed.Length == 0 ? fieldName : char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
    }

    /// <summary>
    /// DDD009's heuristic: a <c>[ForeignKey]</c> column named <c>{navigation}{X}</c>, where <c>X</c> is a property of the
    /// referenced type that is not part of its primary key, points at an alternate key (<c>HasPrincipalKey</c>, which
    /// only fluent configuration can declare). Returns <c>X</c>, or null.
    /// </summary>
    private static string? FindAlternateKeyProperty(string navigation, ImmutableArray<string> columns, ITypeSymbol principal,
        ImmutableArray<string> principalKey)
    {
        foreach (var column in columns)
        {
            if (column.Length <= navigation.Length || !column.StartsWith(navigation, System.StringComparison.Ordinal))
                continue;
            var rest = column.Substring(navigation.Length);
            if (principalKey.Any(k => string.Equals(k, rest, System.StringComparison.OrdinalIgnoreCase)))
                continue;
            for (var t = principal as INamedTypeSymbol; t is not null; t = t.BaseType)
                if (t.GetMembers().OfType<IPropertySymbol>().FirstOrDefault(p =>
                        !p.IsStatic && string.Equals(p.Name, rest, System.StringComparison.OrdinalIgnoreCase)) is { } property)
                    return property.Name;
        }
        return null;
    }

    /// <summary>FK column names of a reference field: <c>[ForeignKey("A,B")]</c>, else <c>{Property}Id</c>.</summary>
    private static ImmutableArray<string> ExtractForeignKeyColumns(IFieldSymbol field)
    {
        var fk = field.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == ForeignKeyAttributeFullName)
            ?.ConstructorArguments.FirstOrDefault().Value as string;
        if (fk != null)
            return fk.Split(',').Select(c => c.Trim()).Where(c => c.Length > 0).ToImmutableArray();
        var trimmed = field.Name.TrimStart('_');
        if (trimmed.Length == 0) return ImmutableArray<string>.Empty;
        return ImmutableArray.Create(char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1) + "Id");
    }

    /// <summary>
    /// Accessor modifier for the generated setter: the same accessibility as the backing field.
    /// A public field gives a plain (public) setter, so no modifier is emitted.
    /// </summary>
    private static string ToAccessorModifier(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => string.Empty,
        Accessibility.Internal => "internal ",
        Accessibility.Protected => "protected ",
        Accessibility.ProtectedOrInternal => "protected internal ",
        Accessibility.ProtectedAndInternal => "private protected ",
        _ => "private ",
    };

    /// <summary>
    /// Render the field's attributes (other than the generator's own) that are valid on a property,
    /// as fully-qualified attribute text, so they can be copied onto the generated property.
    /// EF Core reads mapping attributes such as [ForeignKey] from the navigation property only.
    /// </summary>
    private static ImmutableArray<string> ExtractPropertyAttributes(IFieldSymbol field)
    {
        var result = ImmutableArray.CreateBuilder<string>();
        foreach (var attr in field.GetAttributes())
        {
            var cls = attr.AttributeClass;
            if (cls is null || cls.TypeKind == TypeKind.Error) continue;

            var name = cls.ToDisplayString();
            if (name == GenerateNavigationAttributeFullName || name == GenerateAddRemoveAttributeFullName
                || name == DeleteOrphansAttributeFullName)
                continue;
            if (!IsValidOnProperty(cls)) continue;

            var args = attr.ConstructorArguments.Select(a => a.ToCSharpString())
                .Concat(attr.NamedArguments.Select(na => $"{na.Key} = {na.Value.ToCSharpString()}"));

            result.Add($"[global::{name}({string.Join(", ", args)})]");
        }
        return result.ToImmutable();
    }

    private static bool IsValidOnProperty(INamedTypeSymbol attributeClass)
    {
        for (var t = attributeClass; t is not null; t = t.BaseType)
        {
            var usage = t.GetAttributes().FirstOrDefault(a =>
                a.AttributeClass?.ToDisplayString() == "System.AttributeUsageAttribute");
            if (usage is null) continue;
            if (usage.ConstructorArguments.Length == 0 || usage.ConstructorArguments[0].Value is not int targets)
                return true;
            return (targets & (int)System.AttributeTargets.Property) != 0;
        }
        return true; // no [AttributeUsage] anywhere means AttributeTargets.All
    }

    internal static (bool IsCollection, (string FullName, string ShortName) Element) ResolveType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named && named.IsGenericType && named.TypeArguments.Length == 1)
        {
            var def = named.ConstructedFrom.ToDisplayString();
            switch (def)
            {
                case "System.Collections.Generic.HashSet<T>":
                case "System.Collections.Generic.List<T>":
                case "System.Collections.Generic.ICollection<T>":
                case "System.Collections.Generic.IList<T>":
                case "System.Collections.Generic.IReadOnlyCollection<T>":
                case "System.Collections.Generic.IReadOnlyList<T>":
                case "System.Collections.Generic.IEnumerable<T>":
                    var elem = named.TypeArguments[0];
                    return (true, (elem.ToDisplayString(), elem.Name));
            }
        }

        var t = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        return (false, (t.ToDisplayString(), t.Name));
    }

    private static bool IsNullLiteral(ExpressionSyntax expr) =>
        expr is LiteralExpressionSyntax lit &&
        lit.Token.Text == "null";

    private static ImmutableArray<ConstructorSignature> ExtractConstructors(
        INamedTypeSymbol symbol,
        ClassDeclarationSyntax classSyntax)
    {
        var builder = ImmutableArray.CreateBuilder<ConstructorSignature>();

        foreach (var ctorSyntax in classSyntax.Members.OfType<ConstructorDeclarationSyntax>())
        {
            var paramTypes = ctorSyntax.ParameterList.Parameters
                .Select(p => p.Type?.ToString() ?? string.Empty)
                .ToImmutableArray();

            var assigned = ImmutableHashSet.CreateBuilder<string>();
            CollectAssignedFieldNames(ctorSyntax, assigned);

            builder.Add(new ConstructorSignature(
                parameterTypeNames: paramTypes,
                assignedFieldNames: assigned.ToImmutable(),
                location: ctorSyntax.Identifier.GetLocation()));
        }

        return builder.ToImmutable();
    }

    private static void CollectAssignedFieldNames(SyntaxNode root, ImmutableHashSet<string>.Builder bag)
    {
        foreach (var assign in root.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            var lhs = assign.Left;
            if (lhs is IdentifierNameSyntax id)
            {
                bag.Add(id.Identifier.ValueText);
            }
            else if (lhs is MemberAccessExpressionSyntax mem &&
                     mem.Expression is ThisExpressionSyntax &&
                     mem.Name is IdentifierNameSyntax memId)
            {
                bag.Add(memId.Identifier.ValueText);
            }
        }
    }

    /// <summary>
    /// Run DDD001..DDD003 against the collected graph.
    /// </summary>
    private static void Validate(SourceProductionContext spc, EntityGraph graph)
    {
        foreach (var entity in graph.Entities.Values)
        {
            foreach (var nav in entity.Navigations)
            {
                if (nav.HasGenerateAddRemove && !nav.IsCollection)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.GenerateAddRemoveOnNonCollection,
                        nav.Location ?? entity.Location,
                        nav.FieldName));
                }

                if (nav.IsCollection && !nav.IsInlineInitializedToNonNull)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.CollectionNotInlineInitialized,
                        nav.Location ?? entity.Location,
                        nav.FieldName));
                }
            }

        }

        ValidateSingleWriterPerNavigation(spc, graph);
        ValidatePairing(spc, graph);

        // DDD007: a foreign-key column that gets no generated property
        foreach (var entity in graph.Entities.Values)
            foreach (var (nav, column, reason) in ForeignKeyPropertyEmitter.Plan(entity, graph).Skipped)
                spc.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.ForeignKeyPropertySkipped,
                    nav.Location ?? entity.Location,
                    nav.FieldName, column, reason));

        ValidateOneToOne(spc, graph);

        // DDD009: a [ForeignKey] that looks like one to an alternate key; nothing is generated for it
        foreach (var entity in graph.Entities.Values)
            foreach (var nav in entity.Navigations)
                if (nav.AlternateKeyProperty is { } property)
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.AlternateKeyNotSupported,
                        nav.Location ?? entity.Location,
                        string.Join(",", nav.ForeignKeyColumns), nav.FieldName, nav.ElementTypeShortName, property));
    }

    /// <summary>
    /// DDD008: a reference paired with a reference (one-to-one) needs <c>[ForeignKey]</c> on exactly one side, the
    /// dependent's. DDD010: <c>[DeleteOrphans]</c> only on such a dependent's field.
    /// </summary>
    private static void ValidateOneToOne(SourceProductionContext spc, EntityGraph graph)
    {
        var reported = new HashSet<NavigationField>();
        foreach (var entity in graph.Entities.Values)
        {
            foreach (var nav in entity.Navigations)
            {
                var role = graph.OneToOne(entity, nav, out var inverse);
                if (role == OneToOneRole.Ambiguous && reported.Add(nav))
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.OneToOneWithoutDependent,
                        nav.Location ?? entity.Location,
                        nav.FieldName, entity.ClassName, inverse.Nav.FieldName, inverse.Owner.ClassName,
                        nav.HasExplicitForeignKey ? "both sides" : "neither side"));

                if (nav.HasDeleteOrphans && role != OneToOneRole.Dependent)
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.DeleteOrphansMisplaced,
                        nav.Location ?? entity.Location,
                        nav.FieldName, entity.ClassName));
            }
        }
    }

    /// <summary>
    /// DDD005: an <c>[InverseProperty]</c> must name a navigation of the target that points back.
    /// DDD004: a reference whose target has collections of the referencing type must be paired with one.
    /// Inherited references are checked from each derived entity, and reported once at their declaration.
    /// </summary>
    private static void ValidatePairing(SourceProductionContext spc, EntityGraph graph)
    {
        foreach (var entity in graph.Entities.Values)
        {
            foreach (var nav in entity.Navigations)
            {
                if (nav.InverseName is null) continue;
                if (!graph.TryGet(nav.ElementTypeFullName, out var target) || target is null) continue;
                var ok = graph.AllNavigations(target).Any(x =>
                    x.Nav.PropertyName == nav.InverseName && graph.IsAssignableTo(entity, x.Nav.ElementTypeFullName));
                if (!ok)
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.InvalidInverseProperty,
                        nav.Location ?? entity.Location,
                        nav.InverseName, nav.FieldName, target.ClassName, entity.ClassName));
            }
        }

        var reported = new HashSet<NavigationField>();
        foreach (var entity in graph.Entities.Values)
        {
            foreach (var end in graph.AllNavigations(entity))
            {
                var nav = end.Nav;
                if (nav.IsCollection || nav.InverseName != null) continue;
                if (!graph.TryGet(nav.ElementTypeFullName, out var target) || target is null) continue;
                var hasCollectionsOfEntity = graph.AllNavigations(target).Any(x =>
                    x.Nav.IsCollection && graph.IsAssignableTo(entity, x.Nav.ElementTypeFullName));
                if (!hasCollectionsOfEntity || graph.FindInverse(entity, nav) is not null) continue;
                if (!reported.Add(nav)) continue;
                spc.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.ReferenceWithoutInverse,
                    nav.Location ?? entity.Location,
                    nav.FieldName, entity.ClassName, target.ClassName));
            }
        }
    }

    /// <summary>
    /// DDD003: a collection navigation may be written by at most one generated add/remove pair —
    /// either its own <c>[GenerateAddRemove]</c> methods or, as a sibling, another collection's.
    /// Two writers mean two aggregates claim to manage the same relationship (e.g. an association
    /// collection marked <c>[GenerateAddRemove]</c> whose methods would re-add/delete the element).
    /// </summary>
    private static void ValidateSingleWriterPerNavigation(SourceProductionContext spc, EntityGraph graph)
    {
        // "Owner.field" -> methods (Owner.addToX) that write it
        var writers = new Dictionary<string, List<(string Method, EntityModel Owner, NavigationField Field)>>();

        void Record(string target, string method, EntityModel owner, NavigationField field)
        {
            if (!writers.TryGetValue(target, out var list))
                writers[target] = list = new List<(string, EntityModel, NavigationField)>();
            list.Add((method, owner, field));
        }

        foreach (var owner in graph.Entities.Values)
        {
            foreach (var nav in owner.Navigations)
            {
                if (!nav.IsCollection || !nav.HasGenerateAddRemove) continue;

                var method = $"{owner.ClassName}.addTo{nav.PropertyName}";
                Record($"{owner.ClassName}.{nav.FieldName}", method, owner, nav);

                if (!graph.TryGet(nav.ElementTypeFullName, out var element) || element is null) continue;
                var inverses = graph.InversesOf(owner, nav);
                if (inverses.Count > 0 && inverses.All(i => i.Inverse.Nav.IsCollection)) continue;   // link/unlink: no siblings
                foreach (var sibling in AddRemoveEmitter.ResolveSiblings(owner, nav, element, graph))
                    Record($"{sibling.Parent.ClassName}.{sibling.SiblingFieldName}", method, owner, nav);
            }
        }

        var reported = new HashSet<string>();
        foreach (var pair in writers)
        {
            var distinct = pair.Value.GroupBy(w => w.Method).Select(g => g.First()).ToList();
            if (distinct.Count < 2) continue;

            var methods = string.Join(", ", distinct.Select(w => w.Method));
            foreach (var w in distinct)
            {
                if (!reported.Add(w.Method + "|" + pair.Key)) continue;
                spc.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.MultipleWritersForNavigation,
                    w.Field.Location ?? w.Owner.Location,
                    pair.Key, methods));
            }
        }
    }
}
