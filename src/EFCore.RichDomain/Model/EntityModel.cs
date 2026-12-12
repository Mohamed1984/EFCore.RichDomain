using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace EFCore.RichDomain.Model;

/// <summary>
/// Immutable description of one <c>[ModelEntity]</c> class, produced by the syntax
/// pipeline and consumed by <see cref="EntityGraph"/> and all emitters.
/// </summary>
internal sealed class EntityModel
{
    public EntityModel(
        string fullName,
        string @namespace,
        string className,
        ImmutableArray<string> primaryKeyColumns,
        ImmutableArray<NavigationField> navigations,
        ImmutableArray<ConstructorSignature> constructors,
        Location? location,
        string? baseEntityFullName = null,
        bool isSealed = false,
        bool isAbstract = false,
        ImmutableHashSet<string>? memberNames = null)
    {
        MemberNames = memberNames ?? ImmutableHashSet<string>.Empty;
        FullName = fullName;
        Namespace = @namespace;
        ClassName = className;
        PrimaryKeyColumns = primaryKeyColumns;
        Navigations = navigations;
        Constructors = constructors;
        Location = location;
        BaseEntityFullName = baseEntityFullName;
        IsSealed = isSealed;
        IsAbstract = isAbstract;
    }

    /// <summary>
    /// Full name of the nearest base class that is also a <c>[ModelEntity]</c>, or null.
    /// Its navigations are inherited by this entity.
    /// </summary>
    public string? BaseEntityFullName { get; }

    /// <summary>
    /// True when some base class is also a <c>[ModelEntity]</c>. Such a class chains its DbContext
    /// constructor to the base one and does not redeclare the context fields.
    /// </summary>
    public bool HasModelEntityBase => BaseEntityFullName != null;

    /// <summary>
    /// Names of the members written in the class and its base classes (generated members are not visible to the
    /// generator). A foreign-key column with a member of the same name is a CLR property, not a shadow property.
    /// </summary>
    public ImmutableHashSet<string> MemberNames { get; }

    public bool IsSealed { get; }

    public bool IsAbstract { get; }

    /// <summary>Fully qualified name, e.g. <c>TestModel.Model.Course</c>.</summary>
    public string FullName { get; }

    public string Namespace { get; }
    public string ClassName { get; }

    /// <summary>
    /// Primary key column names, taken from <c>[PrimaryKey(...)]</c> on the class
    /// or — as a fallback — from properties annotated with <c>[Key]</c>.
    /// </summary>
    public ImmutableArray<string> PrimaryKeyColumns { get; }

    public ImmutableArray<NavigationField> Navigations { get; }

    public ImmutableArray<ConstructorSignature> Constructors { get; }

    public Location? Location { get; }
}
