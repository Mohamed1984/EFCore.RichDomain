using System.Collections.Immutable;
using System.Linq;

namespace EFCore.RichDomain.Model;

/// <summary>
/// A single [GenerateNavigation] field inside a [ModelEntity] class.
/// Carries both the "shape" of the navigation (single-ref vs collection, element type)
/// and the handful of syntax-level flags required for validation
/// (inline-initialization, accessibility).
/// </summary>
internal sealed class NavigationField
{
    public NavigationField(
        string fieldName,
        string elementTypeFullName,
        string elementTypeShortName,
        bool isCollection,
        bool hasGenerateAddRemove,
        bool isInlineInitializedToNonNull,
        string accessibility,
        Microsoft.CodeAnalysis.Location? location,
        bool isNullable = false,
        string setterModifier = "private ",
        ImmutableArray<string> propertyAttributes = default,
        string? inverseName = null,
        ImmutableArray<string> foreignKeyColumns = default,
        bool hasExplicitForeignKey = false,
        ImmutableArray<string> principalKeyColumns = default,
        ImmutableArray<string?> principalKeyClrTypes = default,
        bool targetIsOwned = false,
        string? alternateKeyProperty = null,
        bool hasDeleteOrphans = false)
    {
        TargetIsOwned = targetIsOwned;
        AlternateKeyProperty = alternateKeyProperty;
        HasDeleteOrphans = hasDeleteOrphans;
        HasExplicitForeignKey = hasExplicitForeignKey;
        PrincipalKeyColumns = principalKeyColumns.IsDefault ? ImmutableArray<string>.Empty : principalKeyColumns;
        PrincipalKeyClrTypes = principalKeyClrTypes.IsDefault ? ImmutableArray<string?>.Empty : principalKeyClrTypes;
        FieldName = fieldName;
        ElementTypeFullName = elementTypeFullName;
        ElementTypeShortName = elementTypeShortName;
        IsCollection = isCollection;
        HasGenerateAddRemove = hasGenerateAddRemove;
        IsInlineInitializedToNonNull = isInlineInitializedToNonNull;
        Accessibility = accessibility;
        Location = location;
        IsNullable = isNullable;
        SetterModifier = setterModifier;
        PropertyAttributes = propertyAttributes.IsDefault ? ImmutableArray<string>.Empty : propertyAttributes;
        InverseName = inverseName;
        ForeignKeyColumns = foreignKeyColumns.IsDefault ? ImmutableArray<string>.Empty : foreignKeyColumns;
    }

    /// <summary>
    /// For a reference: its FK column names, from <c>[ForeignKey("A,B")]</c> on the field, or the
    /// <c>{Property}Id</c> convention. Empty for collections.
    /// </summary>
    public ImmutableArray<string> ForeignKeyColumns { get; }

    /// <summary>
    /// For a reference: its type carries <c>[Owned]</c>. EF stores it in the owner's table (no foreign key), so no
    /// foreign-key property is planned for it.
    /// </summary>
    public bool TargetIsOwned { get; }

    /// <summary>
    /// For a reference whose <c>[ForeignKey]</c> column is <c>{navigation}{X}</c> with <c>X</c> a non-key property of
    /// the referenced type: that property's name, e.g. <c>Code</c> for <c>CurrencyCode</c>. The relationship looks
    /// like one to an alternate key, which the generator does not support (DDD009). Null otherwise.
    /// </summary>
    public string? AlternateKeyProperty { get; }

    /// <summary>True when the field carries <c>[DeleteOrphans]</c> (valid on a one-to-one dependent only, DDD010).</summary>
    public bool HasDeleteOrphans { get; }

    /// <summary>True when the field carries <c>[ForeignKey]</c>.</summary>
    public bool HasExplicitForeignKey { get; }

    /// <summary>
    /// For a reference: the referenced entity's primary-key columns, in key order (<c>[PrimaryKey]</c> or
    /// <c>[Key]</c> on it or a base, else <c>Id</c>). Empty for collections.
    /// </summary>
    public ImmutableArray<string> PrincipalKeyColumns { get; }

    /// <summary>
    /// Parallel to <see cref="PrincipalKeyColumns"/>: the CLR type of the referenced entity's property for that key
    /// column, or null when it has none (the key column is a shadow property there, e.g. part of its own foreign key).
    /// </summary>
    public ImmutableArray<string?> PrincipalKeyClrTypes { get; }

    /// <summary>
    /// The FK column names as EF Core names them. <c>[ForeignKey("A,B")]</c> when present; otherwise EF's convention:
    /// for each principal key column, the navigation name followed by the key name, unless the key name already starts
    /// with the navigation name (<c>Dean</c> + <c>Id</c> = <c>DeanId</c>; <c>Course</c> + <c>CourseId</c> = <c>CourseId</c>).
    /// Matched to <see cref="PrincipalKeyColumns"/> by position.
    /// </summary>
    public ImmutableArray<string> EfForeignKeyColumns =>
        IsCollection ? ImmutableArray<string>.Empty
        : HasExplicitForeignKey ? ForeignKeyColumns
        : PrincipalKeyColumns.Select(k => k.StartsWith(PropertyName, System.StringComparison.OrdinalIgnoreCase)
                                          ? k : PropertyName + k).ToImmutableArray();

    /// <summary>
    /// The inverse navigation's property name, from <c>[InverseProperty]</c> on this field; null when absent.
    /// </summary>
    public string? InverseName { get; }

    /// <summary>True for a single-ref field declared with a nullable annotation (<c>T? _x</c>).</summary>
    public bool IsNullable { get; }

    /// <summary>
    /// Accessor modifier (with trailing space, or empty for public) of the generated setter.
    /// Equal to the backing field's accessibility.
    /// </summary>
    public string SetterModifier { get; }

    /// <summary>
    /// Attributes declared on the backing field (other than the generator's own) that are valid on
    /// properties, already rendered as fully-qualified C# attribute text. They are copied onto the
    /// generated property so EF Core (which reads the property, not the field) sees them.
    /// </summary>
    public ImmutableArray<string> PropertyAttributes { get; }

    /// <summary>Backing field identifier, e.g. <c>_courses</c>.</summary>
    public string FieldName { get; }

    /// <summary>
    /// For single refs, the field's type FQN. For collections, the element type FQN
    /// (e.g. <c>TestModel.Model.Course</c> for <c>HashSet&lt;Course&gt;</c>).
    /// </summary>
    public string ElementTypeFullName { get; }

    /// <summary>Short (non-qualified) name of the element type, used for naming helpers.</summary>
    public string ElementTypeShortName { get; }

    public bool IsCollection { get; }

    public bool HasGenerateAddRemove { get; }

    /// <summary>True if the field declaration has an initializer that is not a null literal.</summary>
    public bool IsInlineInitializedToNonNull { get; }

    /// <summary>"private" | "internal" | "protected" | "public" | "protected internal" | "private protected".</summary>
    public string Accessibility { get; }

    public Microsoft.CodeAnalysis.Location? Location { get; }

    /// <summary>Pascal-cased public property name derived from the backing field.</summary>
    public string PropertyName => ToPropertyName(FieldName);

    private static string ToPropertyName(string fieldName)
    {
        var trimmed = fieldName.TrimStart('_');
        if (trimmed.Length == 0) return fieldName;
        return char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
    }
}
