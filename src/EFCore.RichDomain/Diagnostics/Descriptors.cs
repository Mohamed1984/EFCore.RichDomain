using Microsoft.CodeAnalysis;

namespace EFCore.RichDomain.Diagnostics;

/// <summary>
/// All DiagnosticDescriptors emitted by the DDD model generator.
/// Codes are namespaced <c>DDD001..</c> so they are easy to grep and suppress.
/// </summary>
internal static class Descriptors
{
    private const string Category = "EFCore.RichDomain";

    public static readonly DiagnosticDescriptor GenerateAddRemoveOnNonCollection = new(
        id: "DDD001",
        title: "[GenerateAddRemove] is only valid on collection fields",
        messageFormat: "Field '{0}' is decorated with [GenerateAddRemove] but is not a supported collection type (HashSet<T>, List<T>, ICollection<T>, ...)",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CollectionNotInlineInitialized = new(
        id: "DDD002",
        title: "Collection navigation must be inline-initialized to a non-null value",
        messageFormat: "Collection navigation field '{0}' must not be left null",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MultipleWritersForNavigation = new(
        id: "DDD003",
        title: "A navigation may be maintained by only one generated add/remove",
        messageFormat: "Navigation '{0}' is written by more than one generated add/remove method ({1}). Keep [GenerateAddRemove] only on the collection that owns the element's lifecycle; maintain association collections manually.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ReferenceWithoutInverse = new(
        id: "DDD004",
        title: "Reference navigation has no determinable inverse",
        messageFormat: "Reference '{0}' of '{1}' has no determinable inverse, although '{2}' has collections of its type; generated add/remove will not keep them in step. Pair it with [InverseProperty].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidInverseProperty = new(
        id: "DDD005",
        title: "[InverseProperty] does not name a matching navigation",
        messageFormat: "[InverseProperty(\"{0}\")] on '{1}' does not name a navigation of '{2}' that points back to '{3}'",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ForeignKeyPropertySkipped = new(
        id: "DDD007",
        title: "No foreign-key property can be generated",
        messageFormat: "No {1} property can be generated for '{0}': {2}. Without it the foreign key stays a shadow property the setter can't keep in step (lost nulls, failed moves). Give the key a property, or mark it with [Key] or [PrimaryKey].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor OneToOneWithoutDependent = new(
        id: "DDD008",
        title: "A one-to-one relationship needs [ForeignKey] on exactly one side",
        messageFormat: "'{0}' of '{1}' and '{2}' of '{3}' form a one-to-one relationship with [ForeignKey] on {4}. Put [ForeignKey] on the dependent's reference to its owner only; the dependent holds the foreign key.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AlternateKeyNotSupported = new(
        id: "DDD009",
        title: "Alternate keys are not supported by [GenerateNavigation]",
        messageFormat: "'{0}' on '{1}' looks like a foreign key to the alternate key '{2}.{3}'. Alternate (non-primary) keys aren't supported by [GenerateNavigation]: reference {2} by its primary key, or map this relationship without [GenerateNavigation].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DeleteOrphansMisplaced = new(
        id: "DDD010",
        title: "[DeleteOrphans] belongs on the dependent's reference of a one-to-one relationship",
        messageFormat: "[DeleteOrphans] on '{0}' of '{1}' has no effect: it belongs on the dependent's reference to its owner in a one-to-one relationship (the field with [ForeignKey], paired with a reference)",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>DDD006 too: a hand-written write to a generated foreign-key property or its backing field.</summary>
    public static readonly DiagnosticDescriptor DirectWriteToForeignKey = new(
        id: "DDD006",
        title: "Hand-written change to a generated foreign key",
        messageFormat: "'{0}' is the foreign key of '{1}'; only the generated setter of '{1}' writes it, so a direct write leaves the reference out of step. Set '{1}' instead.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DirectCallToNavigationHook = new(
        id: "DDD006",
        title: "Hand-written call to a generated navigation hook",
        messageFormat: "'{0}' is called only by the generated setter of '{1}', which also writes the foreign key and the reference. Set '{1}' instead.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DirectWriteToPairedNavigation = new(
        id: "DDD006",
        title: "Hand-written change to a navigation that generated code keeps in step with its inverse",
        messageFormat: "'{0}' of '{1}' is paired with '{2}'; changing it directly leaves the inverse out of step. Use {3}.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
