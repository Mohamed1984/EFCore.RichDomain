using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace EFCore.RichDomain.Model;

/// <summary>A navigation together with the entity that declares it (the entity itself or a base).</summary>
internal readonly struct NavEnd
{
    public NavEnd(EntityModel owner, NavigationField nav)
    {
        Owner = owner;
        Nav = nav;
    }

    /// <summary>The entity whose source declares the navigation's backing field.</summary>
    public EntityModel Owner { get; }

    public NavigationField Nav { get; }
}

/// <summary>The part a reference plays in a one-to-one relationship (a reference paired with a reference).</summary>
internal enum OneToOneRole
{
    /// <summary>Not paired with a reference (a many-to-one, or unpaired).</summary>
    None,
    /// <summary>Carries <c>[ForeignKey]</c>: the dependent's reference to its owner; it holds the foreign key.</summary>
    Dependent,
    /// <summary>The owner's reference to its dependent; no foreign key on this side.</summary>
    Principal,
    /// <summary><c>[ForeignKey]</c> on neither side or on both (DDD008).</summary>
    Ambiguous,
}

/// <summary>
/// In-memory E/R graph built once per compilation from the collected <see cref="EntityModel"/>s.
/// Pairs navigations with their inverses the way EF Core does:
/// <c>[InverseProperty]</c> first (on either side), then the convention of exactly one
/// unannotated navigation in each direction. Navigations inherited from <c>[ModelEntity]</c>
/// base classes take part in the pairing.
/// </summary>
internal sealed class EntityGraph
{
    private readonly Dictionary<string, EntityModel> _byFullName;

    private EntityGraph(Dictionary<string, EntityModel> byFullName)
    {
        _byFullName = byFullName;
    }

    public IReadOnlyDictionary<string, EntityModel> Entities => _byFullName;

    public bool TryGet(string fullName, out EntityModel? entity)
    {
        var ok = _byFullName.TryGetValue(fullName, out var e);
        entity = e;
        return ok;
    }

    public static EntityGraph Build(ImmutableArray<EntityModel> entities)
    {
        var byFullName = entities
            .GroupBy(e => e.FullName)
            .ToDictionary(g => g.Key, g => g.First());
        return new EntityGraph(byFullName);
    }

    /// <summary>The entity and its <c>[ModelEntity]</c> bases, nearest first.</summary>
    public IEnumerable<EntityModel> SelfAndBases(EntityModel entity)
    {
        for (EntityModel? t = entity; t != null;
             t = t.BaseEntityFullName is { } b && _byFullName.TryGetValue(b, out var bm) ? bm : null)
            yield return t;
    }

    /// <summary>The entity's own navigations followed by those inherited from its <c>[ModelEntity]</c> bases.</summary>
    public IEnumerable<NavEnd> AllNavigations(EntityModel entity)
    {
        foreach (var t in SelfAndBases(entity))
            foreach (var n in t.Navigations)
                yield return new NavEnd(t, n);
    }

    /// <summary>True when <paramref name="entity"/> is, or derives from, the entity named <paramref name="fullName"/>.</summary>
    public bool IsAssignableTo(EntityModel entity, string fullName) =>
        SelfAndBases(entity).Any(t => t.FullName == fullName);

    /// <summary>
    /// The inverse of <paramref name="nav"/> as seen from <paramref name="entity"/> (which declares or inherits it),
    /// or null when there is none or it cannot be determined.
    /// </summary>
    public NavEnd? FindInverse(EntityModel entity, NavigationField nav)
    {
        if (!_byFullName.TryGetValue(nav.ElementTypeFullName, out var target)) return null;
        var targetNavs = AllNavigations(target).ToList();

        // 1. [InverseProperty] on this navigation
        if (nav.InverseName != null)
        {
            var named = targetNavs.Where(x => x.Nav.PropertyName == nav.InverseName).ToList();
            return named.Count == 1 ? named[0] : null;
        }

        // 2. [InverseProperty] on the other side naming this one; the element type picks between
        //    e.g. Teacher._registrarTakenCreditCourses and Teacher._registrarTakenLevelCourses
        var namingThis = targetNavs.Where(x => x.Nav.InverseName == nav.PropertyName
                                            && IsAssignableTo(entity, x.Nav.ElementTypeFullName)).ToList();
        if (namingThis.Count == 1) return namingThis[0];
        if (namingThis.Count > 1) return null;

        // 3. convention, as in EF Core: exactly one unannotated navigation in each direction
        var back = targetNavs.Where(x => IsFree(x) && !ReferenceEquals(x.Nav, nav)
                                      && IsAssignableTo(entity, x.Nav.ElementTypeFullName)).ToList();
        var forth = AllNavigations(entity).Where(x => IsFree(x)
                                                   && x.Nav.ElementTypeFullName == target.FullName).ToList();
        return back.Count == 1 && forth.Count == 1 ? back[0] : null;
    }

    /// <summary>
    /// The inverses generated code on <paramref name="declaring"/> must keep in step for <paramref name="nav"/>.
    /// When the declaring entity pairs the navigation itself, that single inverse (no type test).
    /// Otherwise one entry per derived entity that pairs it, e.g. <c>TakenCourseBase.Registrar</c> or
    /// <c>TakenCourseBase.Teachers</c> pair with a different Teacher collection for each subclass
    /// (<c>TypeTest</c> names that subclass). Such members are declared abstract in the base and overridden in each
    /// subclass with its typed inverse (<see cref="IsPerSubclass"/>).
    /// </summary>
    public List<(EntityModel? TypeTest, NavEnd Inverse)> InversesOf(EntityModel declaring, NavigationField nav)
    {
        var result = new List<(EntityModel?, NavEnd)>();
        if (FindInverse(declaring, nav) is { } own)
        {
            result.Add((null, own));
            return result;
        }
        foreach (var derived in _byFullName.Values)
        {
            if (derived == declaring || !IsAssignableTo(derived, declaring.FullName)) continue;
            if (FindInverse(derived, nav) is { } inv && result.All(r => !ReferenceEquals(r.Item2.Nav, inv.Nav)))
                result.Add((derived, inv));
        }
        return result;
    }

    /// <summary>The inverse collections a reference setter on <paramref name="declaring"/> must keep in step.</summary>
    public List<(EntityModel? TypeTest, NavEnd Inverse)> SetterInverses(EntityModel declaring, NavigationField reference) =>
        InversesOf(declaring, reference).Where(i => i.Inverse.Nav.IsCollection).ToList();

    /// <summary>
    /// True when the generated members of <paramref name="nav"/> depend on the subclass: <paramref name="declaring"/>
    /// does not pair it itself, and its derived entities pair it with their own inverse collections
    /// (e.g. <c>TakenCourseBase.Registrar</c>, <c>TakenCourseBase.Teachers</c>). The base then declares the members
    /// abstract (virtual in a non-abstract base) and each subclass overrides them with typed code.
    /// Applies to a reference whose inverses are collections, and to a <c>[GenerateAddRemove]</c> many-to-many collection.
    /// </summary>
    public bool IsPerSubclass(EntityModel declaring, NavigationField nav)
    {
        var inverses = InversesOf(declaring, nav);
        if (inverses.Count == 0 || inverses[0].TypeTest == null) return false;
        return nav.IsCollection
            ? nav.HasGenerateAddRemove && inverses.All(i => i.Inverse.Nav.IsCollection)
            : inverses.Any(i => i.Inverse.Nav.IsCollection);
    }

    /// <summary>
    /// The per-subclass navigations <paramref name="entity"/> inherits (see <see cref="IsPerSubclass"/>), each with its
    /// declaring entity and the inverse collection as seen from <paramref name="entity"/> (null when it has none).
    /// Empty for an abstract entity: its concrete subclasses override.
    /// </summary>
    public IEnumerable<(EntityModel Declaring, NavigationField Nav, NavEnd? Inverse)> InheritedPerSubclass(EntityModel entity)
    {
        if (entity.IsAbstract) yield break;
        foreach (var declaring in SelfAndBases(entity).Skip(1))
            foreach (var nav in declaring.Navigations)
                if (IsPerSubclass(declaring, nav))
                    yield return (declaring, nav,
                        FindInverse(entity, nav) is { } inverse && inverse.Nav.IsCollection ? inverse : null);
    }

    /// <summary>
    /// The role of reference <paramref name="nav"/> (declared on or inherited by <paramref name="entity"/>) in a
    /// one-to-one relationship, and its inverse reference. The dependent is the side whose field has <c>[ForeignKey]</c>,
    /// as EF Core decides: on the owner's navigation, EF would make the owner the dependent (with a shadow key).
    /// </summary>
    public OneToOneRole OneToOne(EntityModel entity, NavigationField nav, out NavEnd inverse)
    {
        inverse = default;
        if (nav.IsCollection || FindInverse(entity, nav) is not { } found || found.Nav.IsCollection
            || ReferenceEquals(found.Nav, nav))
            return OneToOneRole.None;
        inverse = found;
        return nav.HasExplicitForeignKey == found.Nav.HasExplicitForeignKey ? OneToOneRole.Ambiguous
            : nav.HasExplicitForeignKey ? OneToOneRole.Dependent
            : OneToOneRole.Principal;
    }

    public OneToOneRole OneToOne(EntityModel entity, NavigationField nav) => OneToOne(entity, nav, out _);

    /// <summary>
    /// True when <paramref name="end"/> carries no <c>[InverseProperty]</c> and no other navigation names it.
    /// Only such navigations are paired by convention.
    /// </summary>
    private bool IsFree(NavEnd end)
    {
        if (end.Nav.InverseName != null) return false;
        foreach (var e in _byFullName.Values)
            foreach (var n in e.Navigations)
                if (n.InverseName == end.Nav.PropertyName
                    && _byFullName.TryGetValue(n.ElementTypeFullName, out var pointedTo)
                    && IsAssignableTo(pointedTo, end.Owner.FullName))
                    return false;
        return true;
    }
}
