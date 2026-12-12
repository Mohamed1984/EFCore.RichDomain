# Diagnostics

The generator reports DDD001–DDD005 and DDD007–DDD010 while it generates. DDD006 comes from an analyzer in the same package, which runs on your hand-written code. Generated files aren't analyzed.

| Id | Severity | Summary |
|---|---|---|
| [DDD001](#ddd001) | Error | `[GenerateAddRemove]` on a field that isn't a collection |
| [DDD002](#ddd002) | Error | a collection navigation field isn't initialized inline |
| [DDD003](#ddd003) | Error | a navigation is written by more than one generated add/remove method |
| [DDD004](#ddd004) | Warning | a reference has no determinable inverse, although the target has collections of its type |
| [DDD005](#ddd005) | Error | `[InverseProperty]` doesn't name a navigation that points back |
| [DDD006](#ddd006) | Error | hand-written change that bypasses generated code |
| [DDD007](#ddd007) | Error | no foreign-key property can be generated |
| [DDD008](#ddd008) | Error | a one-to-one relationship with `[ForeignKey]` on neither side or both |
| [DDD009](#ddd009) | Error | a `[ForeignKey]` to an alternate key |
| [DDD010](#ddd010) | Error | `[DeleteOrphans]` on a field that isn't a one-to-one dependent's reference |

## DDD001

**`[GenerateAddRemove]` is only valid on collection fields.**

```csharp
[GenerateNavigation, GenerateAddRemove] internal Department _department = null!;   // DDD001
```

Remove the attribute. A reference changes through its property's setter.

## DDD002

**Collection navigation must be initialized inline to a non-null value.** The generated code adds to the field before EF has loaded anything.

```csharp
[GenerateNavigation] internal HashSet<Course> _courses;          // DDD002
[GenerateNavigation] internal HashSet<Course> _courses = new();  // fixed
```

## DDD003

**A navigation may be maintained by only one generated add/remove pair.** `removeFrom` on a collection also updates the element's other parents' collections, so two `[GenerateAddRemove]` collections can end up writing each other's sets. That means two aggregates claim the same child.

```csharp
public partial class Student { [GenerateNavigation, GenerateAddRemove] internal HashSet<Enrollment> _enrollments = new(); }
public partial class Course  { [GenerateNavigation, GenerateAddRemove] internal HashSet<Enrollment> _enrollments = new(); }   // DDD003
```

Keep `[GenerateAddRemove]` only on the collection whose aggregate owns the element's lifecycle (here `Student`). The other collection is still updated when an enrollment is created or removed.

## DDD004

**Reference navigation has no determinable inverse** (warning). The target type has collections of the referencing type, but the generator can't tell which one pairs with this reference: neither side has `[InverseProperty]`, and the convention (exactly one navigation in each direction) doesn't apply. Without a pair, setters and add/remove don't keep those collections in step.

```csharp
public partial class Teacher
{
    [GenerateNavigation] internal HashSet<Course> _taughtCourses = new();
    [GenerateNavigation] internal HashSet<Course> _coordinatedCourses = new();
}

// before: DDD004 on both references, since either collection could be the inverse
public partial class Course
{
    [GenerateNavigation] internal Teacher _lecturer = null!;
    [GenerateNavigation] internal Teacher? _coordinator;
}

// after
public partial class Course
{
    [GenerateNavigation, InverseProperty("TaughtCourses")] internal Teacher _lecturer = null!;
    [GenerateNavigation, InverseProperty("CoordinatedCourses")] internal Teacher? _coordinator;
}
```

## DDD005

**`[InverseProperty]` doesn't name a matching navigation.** The named property doesn't exist on the target, or it doesn't point back to this type. Check the spelling, or use `nameof` with the generated property: `[InverseProperty(nameof(Course.Lecturer))]`.

## DDD006

**Hand-written change that bypasses generated code.** Reported by the analyzer in three forms:

| Form | Example | Use instead |
|---|---|---|
| Changing a paired navigation's field | `_courses.Add(c)` outside generated code; `_department = d` outside a constructor | the property setter, `addTo`/`removeFrom`, `link`/`unlink` |
| Writing a generated foreign key | `DepartmentId = 5`, `_departmentId = 5`, also in constructors | assign the navigation |
| Calling a per-subclass hook | `OnVetChanged(old, value)` | assign the navigation |

Collection operations covered: `Add`, `Remove`, `Clear`, `RemoveWhere`, `UnionWith`, `ExceptWith`, `IntersectWith`, `SymmetricExceptWith`.

Assigning a reference field directly in a constructor is allowed. Unpaired navigations, those with no inverse, aren't restricted.

## DDD007

**No foreign-key property can be generated.** Without a property, the foreign key would be a shadow property that the setter can't write: assigning null to a reference that was never loaded would be lost, and moves could fail. Causes:

| Cause | Fix |
|---|---|
| The referenced type's key has no property (a shadow key, or a key configured only in fluent code) | give the key a property; mark it `[Key]` or `[PrimaryKey]` if it isn't named `Id` or `{Type}Id` |
| A hand-written member already has the foreign key's name | rename the member, or name the column differently with `[ForeignKey]` |
| `[ForeignKey]` lists a different number of columns than the referenced key has | list one column per key part |
| An owned type configured only with fluent `OwnsOne` | mark the type `[Owned]` |

## DDD008

**A one-to-one relationship needs `[ForeignKey]` on exactly one side:** the dependent's reference to its owner. See [One-to-one](one-to-one.md#choosing-the-dependent).

## DDD009

**Alternate keys aren't supported.** The `[ForeignKey]` column is named `{navigation}{X}`, where `X` is a non-key property of the referenced type (for example `CurrencyCode` → `Currency.Code`). That looks like a relationship to an alternate key (`HasPrincipalKey`). Reference the primary key instead, or write the relationship by hand without `[GenerateNavigation]`. See [Limitations](../5-limitations.md#primary-keys-only).

## DDD010

**`[DeleteOrphans]` is misplaced.** It's valid only on the dependent's reference in a one-to-one relationship: the field with `[ForeignKey]`, paired with a reference. Elsewhere it would have no effect.
