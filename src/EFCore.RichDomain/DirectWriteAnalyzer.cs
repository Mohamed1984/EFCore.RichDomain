using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using EFCore.RichDomain.Diagnostics;
using EFCore.RichDomain.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace EFCore.RichDomain;

/// <summary>
/// DDD006: a navigation with a generated inverse may be changed only through generated code
/// (the reference setter, add/remove, link/unlink); unpaired navigations (e.g. Previous/Next) stay free.
/// Reported for a set-changing call on a <c>[GenerateNavigation]</c> collection field, and for an assignment to a
/// <c>[GenerateNavigation]</c> reference field outside a constructor. Also reported for any hand-written write
/// (constructors included) to a generated foreign-key property (<c>DeanId</c>) or its field (<c>_deanId</c>): only
/// the reference's generated setter keeps them in step.
/// <para>
/// An analyzer rather than a generator diagnostic: an analyzer sees the compilation with the generated code, so
/// it resolves receivers such as <c>var year = await LoadAcademicYearAsync();</c>, which a generator cannot.
/// Generated files (<c>// &lt;auto-generated /&gt;</c>) are not analyzed.
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DirectWriteAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Collection methods that change a set's contents.</summary>
    private static readonly ImmutableHashSet<string> SetWriters = ImmutableHashSet.Create(
        "Add", "Remove", "Clear", "RemoveWhere", "UnionWith", "ExceptWith", "IntersectWith", "SymmetricExceptWith");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.DirectWriteToPairedNavigation, Descriptors.DirectWriteToForeignKey,
            Descriptors.DirectCallToNavigationHook);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var navigationAttribute = start.Compilation.GetTypeByMetadataName(
                ForeignKeyNavigationGenerator.GenerateNavigationAttributeFullName);
            if (navigationAttribute is null) return;

            var graph = new Lazy<EntityGraph>(() => BuildGraph(start.Compilation));

            start.RegisterOperationAction(ctx =>
            {
                IFieldSymbol? field;
                if (ctx.Operation is IInvocationOperation invocation)
                {
                    if (!SetWriters.Contains(invocation.TargetMethod.Name)) return;
                    field = (Unwrap(invocation.Instance) as IFieldReferenceOperation)?.Field;
                    if (field is null || !ForeignKeyNavigationGenerator.ResolveType(field.Type).IsCollection) return;
                }
                else if (ctx.Operation is ISimpleAssignmentOperation assignment)
                {
                    // a constructor sets the initial value; EF writes fields itself
                    if (ctx.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor }) return;
                    field = (assignment.Target as IFieldReferenceOperation)?.Field;
                    if (field is null || ForeignKeyNavigationGenerator.ResolveType(field.Type).IsCollection) return;
                }
                else return;

                field = field.OriginalDefinition;
                if (!field.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, navigationAttribute)))
                    return;

                Report(ctx, graph.Value, field);
            }, OperationKind.Invocation, OperationKind.SimpleAssignment);

            // the generated On{Navigation}Changed hooks of per-subclass references: only the base's setter calls them
            start.RegisterOperationAction(ctx =>
            {
                var method = ((IInvocationOperation)ctx.Operation).TargetMethod.OriginalDefinition;
                if (!method.Name.StartsWith("On", StringComparison.Ordinal) || !method.Name.EndsWith("Changed", StringComparison.Ordinal)
                    || !IsGenerated(method))
                    return;
                var navigation = method.Name.Substring(2, method.Name.Length - "On".Length - "Changed".Length);
                var ownerName = FullName(method.ContainingType);
                foreach (var entity in graph.Value.Entities.Values)
                {
                    if (!graph.Value.SelfAndBases(entity).Any(t => t.FullName == ownerName)) continue;
                    foreach (var declaring in graph.Value.SelfAndBases(entity))
                        if (declaring.Navigations.FirstOrDefault(n => !n.IsCollection && n.PropertyName == navigation) is { } nav
                            && graph.Value.IsPerSubclass(declaring, nav))
                        {
                            ctx.ReportDiagnostic(Diagnostic.Create(
                                Descriptors.DirectCallToNavigationHook, ctx.Operation.Syntax.GetLocation(), method.Name, navigation));
                            return;
                        }
                }
            }, OperationKind.Invocation);

            // generated foreign-key properties and fields: no hand-written write anywhere, constructors included
            start.RegisterOperationAction(ctx =>
            {
                var target = ctx.Operation switch
                {
                    IAssignmentOperation a => a.Target,
                    IIncrementOrDecrementOperation i => i.Target,
                    _ => null,
                };
                ISymbol? member = target switch
                {
                    IPropertyReferenceOperation p => p.Property.OriginalDefinition,
                    IFieldReferenceOperation f => f.Field.OriginalDefinition,
                    _ => null,
                };
                if (member is null || !IsGenerated(member)) return;
                if (ForeignKeyNavigationOf(graph.Value, member) is { } navigation)
                    ctx.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.DirectWriteToForeignKey, ctx.Operation.Syntax.GetLocation(), member.Name, navigation));
            }, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment, OperationKind.CoalesceAssignment,
               OperationKind.Increment, OperationKind.Decrement);
        });
    }

    /// <summary>Declared only in generated files (<c>*.g.cs</c>), as the generated foreign-key members are.</summary>
    private static bool IsGenerated(ISymbol member) =>
        member.DeclaringSyntaxReferences.Length > 0
        && member.DeclaringSyntaxReferences.All(r => r.SyntaxTree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The reference whose foreign key <paramref name="member"/> is: a property named after one of its FK columns, or
    /// that column's field (<c>_deanId</c>), on the entity that declares the reference or on a base of it.
    /// </summary>
    private static string? ForeignKeyNavigationOf(EntityGraph graph, ISymbol member)
    {
        var ownerName = FullName(member.ContainingType);
        foreach (var entity in graph.Entities.Values)
        {
            if (!graph.SelfAndBases(entity).Any(t => t.FullName == ownerName)) continue;
            foreach (var nav in entity.Navigations)
            {
                if (nav.IsCollection) continue;
                foreach (var column in nav.EfForeignKeyColumns)
                {
                    var fieldName = "_" + char.ToLowerInvariant(column[0]) + column.Substring(1);
                    if (member is IPropertySymbol && member.Name == column || member is IFieldSymbol && member.Name == fieldName)
                        return nav.PropertyName;
                }
            }
        }
        return null;
    }

    private static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation conversion) operation = conversion.Operand;
        return operation;
    }

    private static void Report(OperationAnalysisContext ctx, EntityGraph graph, IFieldSymbol field)
    {
        var ownerName = FullName(field.ContainingType);
        if (!graph.TryGet(ownerName, out var owner) || owner is null) return;
        var nav = owner.Navigations.FirstOrDefault(n => n.FieldName == field.Name);
        if (nav is null) return;

        var inverses = graph.InversesOf(owner, nav);
        string use;
        if (nav.IsCollection)
        {
            if (inverses.Count == 0) return;
            var manyToMany = inverses.All(i => i.Inverse.Nav.IsCollection);
            use = !nav.HasGenerateAddRemove
                ? manyToMany
                    ? $"[GenerateAddRemove] on '{nav.FieldName}' and its link{nav.PropertyName} / unlink{nav.PropertyName}Async"
                    : $"the '{inverses[0].Inverse.Nav.PropertyName}' setter of '{inverses[0].Inverse.Owner.ClassName}'"
                : manyToMany
                    ? $"link{nav.PropertyName} / unlink{nav.PropertyName}Async"
                    : $"addTo{nav.PropertyName} / removeFrom{nav.PropertyName}";
        }
        else
        {
            // a one-to-one's inverse is a reference, kept in step by the generated setters too
            var oneToOne = graph.OneToOne(owner, nav) is OneToOneRole.Dependent or OneToOneRole.Principal;
            inverses = inverses.Where(i => i.Inverse.Nav.IsCollection || oneToOne).ToList();
            if (inverses.Count == 0) return;
            use = $"the '{nav.PropertyName}' property";
        }
        var inverseNames = string.Join(", ", inverses.Select(i => $"{i.Inverse.Owner.ClassName}.{i.Inverse.Nav.PropertyName}"));

        ctx.ReportDiagnostic(Diagnostic.Create(
            Descriptors.DirectWriteToPairedNavigation,
            ctx.Operation.Syntax.GetLocation(),
            nav.FieldName, owner.ClassName, inverseNames, use));
    }

    /// <summary>The same graph the generator builds, from the <c>[ModelEntity]</c> classes of this compilation.</summary>
    private static EntityGraph BuildGraph(Compilation compilation)
    {
        var models = new List<EntityModel>();
        foreach (var type in AllTypes(compilation.Assembly.GlobalNamespace))
        {
            if (!type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ForeignKeyNavigationGenerator.ModelEntityAttributeFullName))
                continue;
            // the declaration that carries [ModelEntity], as the generator's ForAttributeWithMetadataName sees it
            var declaration = type.DeclaringSyntaxReferences
                .Select(r => r.GetSyntax())
                .OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString().Contains("ModelEntity")));
            if (declaration != null)
                models.Add(ForeignKeyNavigationGenerator.ExtractEntity(type, declaration));
        }
        return EntityGraph.Build(models.ToImmutableArray());
    }

    private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns)
    {
        foreach (var type in ns.GetTypeMembers())
            foreach (var t in SelfAndNested(type))
                yield return t;
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var t in AllTypes(child))
                yield return t;
    }

    private static IEnumerable<INamedTypeSymbol> SelfAndNested(INamedTypeSymbol type)
    {
        yield return type;
        foreach (var nested in type.GetTypeMembers())
            foreach (var t in SelfAndNested(nested))
                yield return t;
    }

    private static string FullName(INamedTypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty);
}
