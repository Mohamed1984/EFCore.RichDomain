using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace EFCore.RichDomain.Model;

/// <summary>
/// Syntactic summary of one instance constructor declared in user code.
/// Used exclusively by the DDD003 validation pass: for each [ModelEntity] class,
/// every constructor (other than the generator-emitted <c>Class(DbContext)</c> one)
/// must assign each <see cref="NavigationField.IsCollection"/> field.
/// </summary>
internal sealed class ConstructorSignature
{
    public ConstructorSignature(
        ImmutableArray<string> parameterTypeNames,
        ImmutableHashSet<string> assignedFieldNames,
        Location? location)
    {
        ParameterTypeNames = parameterTypeNames;
        AssignedFieldNames = assignedFieldNames;
        Location = location;
    }

    /// <summary>Short type names of each parameter, in declaration order.</summary>
    public ImmutableArray<string> ParameterTypeNames { get; }

    /// <summary>Set of simple field identifiers that are the left-hand side of an
    /// assignment somewhere in the constructor body.</summary>
    public ImmutableHashSet<string> AssignedFieldNames { get; }

    public Location? Location { get; }

    /// <summary>True when the signature is exactly <c>(DbContext)</c> — i.e. the ctor
    /// the generator itself produces. This one is exempt from DDD003.</summary>
    public bool IsDbContextSoloCtor =>
        ParameterTypeNames.Length == 1 && ParameterTypeNames[0] == "DbContext";
}
