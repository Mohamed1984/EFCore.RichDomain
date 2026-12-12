# Annotations

The generator's attributes are in the `EFCore.RichDomain.Annotations` namespace (package `EFCore.RichDomain.Annotations`). It also reads a few EF Core and data-annotation attributes, listed after them.

## `[ModelEntity]`

**Target:** class. **Effect:** makes the class part of the generator's model.

```csharp
[ModelEntity]
public partial class Department { ... }
```

- The class must be `partial`.
- One file, `{Namespace}.{Class}.g.cs`, is generated per entity. It's generated even when the entity has no navigations, because it holds the `DbContext` constructor.
- **Root entity** (no `[ModelEntity]` base class). Gets:
  ```csharp
  protected Department(DbContext context) { _context = context; }   // private in a sealed class
  internal DbContext? _context;
  ```
  EF Core uses the constructor when it materializes the entity, and treats `_context` as a service property: it sets it when it loads the entity or starts tracking it. `_context` is null for an entity created in code and not yet added, so its navigations don't try to load.
- **Derived entity** (a `[ModelEntity]` base). Gets only `protected Dog(DbContext context) : base(context) { }`.
- Only `[ModelEntity]` classes take part in relationship pairing. A `[GenerateNavigation]` field may still point to a non-entity type, such as an `[Owned]` type, but no inverse is kept in step for it.

## `[GenerateNavigation]`

**Target:** field. **Effect:** generates a navigation property, its loader, and, for references, the foreign-key properties.

```csharp
[GenerateNavigation] internal Department _department = null!;   // reference, required
[GenerateNavigation] internal Teacher? _advisor;                 // reference, optional
[GenerateNavigation] internal HashSet<Course> _courses = new();  // collection
```

**Field rules**
- **Name:** `_camelCase` becomes the property `CamelCase`.
- **Collections:** `HashSet<T>` or `List<T>`, initialized inline (DDD002 otherwise). `ICollection<T>`, `IList<T>`, `IReadOnlyCollection<T>`, `IReadOnlyList<T>` and `IEnumerable<T>` field types are also recognized as collections.
- **Nullability:** a reference field's nullability decides whether the relationship is optional. `T? _x` gives a nullable property and a nullable foreign key; `T _x = null!` gives a required one.
- **Accessibility:** a reference field's accessibility becomes the setter's. A `private` field gives `private set`, an `internal` field gives `internal set`. Make it as wide as the code that must reassign it.
- **Inverse fields** that the other entity's generated code writes (for example the parent's `_courses`, which the child's setter updates) must be `internal` or wider.
- **Other attributes** on the field that are valid on properties, such as `[ForeignKey]`, `[InverseProperty]` or `[Required]`, are copied to the generated property, where EF Core reads them.

**Generated for a reference** `T _x`:

| Member | Notes |
|---|---|
| `public T X { get; {field access} set; }` | Getter loads once (sync) when the entity is tracked and the value isn't loaded. Setter writes the foreign key, then keeps the inverse in step (see the relationship pages). An identifying reference (all its foreign-key columns are part of the primary key) gets `init` instead of `set`. |
| `public Task<T> LoadXAsync(Func<IQueryable<T>, IQueryable<T>>? includes = null)` | Loads once, asynchronously. `includes` can add `Include` calls to the query. Returns the in-memory value without a query if it's already loaded (also after `Include` or an earlier load). |
| `internal T? XIfLoaded` | The field's value, never loading. |
| `private bool _isXLoaded` | Set by loads and by every assignment. An assigned value, null included, is final: a later read never replaces it with a database value. |
| Foreign-key properties | One per column: `public int XId { get; private set; }`, nullable for an optional reference. See [Keys and foreign keys](#keys-and-foreign-keys). |

**Generated for a collection** `HashSet<T> _xs`:

| Member | Notes |
|---|---|
| `public IReadOnlyCollection<T> Xs { get; }` | Loads the whole collection once (sync) when the entity is tracked. Items already in memory are kept: EF adds only rows it doesn't track yet. |
| `public Task<IReadOnlyCollection<T>> LoadXsAsync(Func<IQueryable<T>, IQueryable<T>>? subQuery = null)` | Without `subQuery`, loads the whole collection once. With it, loads only the matching rows and returns the filter applied to rows in memory plus the loaded ones; a filtered load doesn't mark the collection loaded. |
| `private bool _isXsLoaded` | |

## `[GenerateAddRemove]`

**Target:** a collection field that also has `[GenerateNavigation]` (DDD001 on a reference). **Effect:** generates methods for the entity's own business methods to change the collection. What it generates depends on the inverse:

| Inverse | Generated | Details |
|---|---|---|
| A reference (one-to-many), or none | `private void addToXs(T item)`, `private void removeFromXs(T item)` | [Many-to-one](many-to-one.md#add-and-remove) |
| A collection (many-to-many) | `private protected bool linkXs(T item)`, `private protected Task<bool> unlinkXsAsync(T item)` | [Many-to-many](many-to-many.md#link-and-unlink) |

The methods are private (or `private protected` so derived entities can call them): expose them through business methods that enforce your rules. The element type must be a `[ModelEntity]`; otherwise nothing is generated.

DDD003 reports a collection that two generated add/remove pairs would write: two aggregates claiming the same relationship.

## `[DeleteOrphans]`

**Target:** the dependent's reference to its owner in a one-to-one relationship: the field with `[ForeignKey]`. DDD010 is reported anywhere else.

**Effect:** the generated property gets `[DeleteBehavior(DeleteBehavior.ClientCascade)]`. When the owner is given a new dependent, EF deletes the replaced one at `SaveChanges`. EF's own `[DeleteBehavior]` attribute can't go on a field, which is why this attribute exists.

```csharp
[GenerateNavigation, ForeignKey("CitizenId"), DeleteOrphans]
internal Citizen _citizen = null!;
```

Also set the orphan timing in the context's constructors. With the default, `Immediate`, a replaced dependent that's moved to another owner afterwards is still deleted:

```csharp
using Microsoft.EntityFrameworkCore.ChangeTracking;

public MyContext(DbContextOptions<MyContext> options) : base(options)
    => ChangeTracker.DeleteOrphansTiming = CascadeTiming.OnSaveChanges;
```

See [One-to-one](one-to-one.md) for the full behavior.

## EF Core and data-annotation attributes the generator reads

The generator reads the model from attributes only. It never sees `OnModelCreating`.

| Attribute | Where | Used for |
|---|---|---|
| `[Key]` (`System.ComponentModel.DataAnnotations`) | key properties | the entity's primary key; composite with several `[Key]` properties |
| `[PrimaryKey("A", "B")]` (`Microsoft.EntityFrameworkCore`) | the class | the primary key, composite or not |
| `[ForeignKey("A,B")]` (`...DataAnnotations.Schema`) | the reference field | the foreign-key column names; in a one-to-one, it marks the dependent |
| `[InverseProperty("Name")]` (`...DataAnnotations.Schema`) | either navigation field | pairs a navigation with the named property on the other entity |
| `[Owned]` (`Microsoft.EntityFrameworkCore`) | the referenced type | no foreign key is generated for a reference to an owned type |

### Keys and foreign keys

**Primary key discovery** follows EF Core's rules:
1. `[PrimaryKey]` or `[Key]` on the type or its nearest base class that has one;
2. otherwise a property named `Id` or `{Type}Id` (case ignored) on the type or a base;
3. otherwise `Id` is assumed. If no such property exists, the key is a shadow key, and references to the type get DDD007.

**Foreign-key columns** of a reference `_x`:
- the names in `[ForeignKey("A,B")]`;
- otherwise `X{KeyPart}` for each part of the principal's key: `DepartmentId` for `_department` → `Department.Id`. A key part whose name already starts with the property name is used as is: `_book` → `Book.BookId` gives `BookId`. This is EF's naming.

One property is generated per column, typed like the principal's key property (`int`, `Guid`, `string`...) and nullable when every reference using the column is optional. Its setter is private: only the navigation's setter writes it. When EF wouldn't bind the property by convention (an implicit name that isn't `{navigation}{key}`), the generator adds `[ForeignKey]` to the navigation for you.

Two references may share a column, for example a composite key part. The property is generated once, and every reference's setter writes it.

DDD007 reports a column that can't get a property: a hand-written member already has that name, the column count doesn't match the principal's key, or the principal's key has no property. DDD009 reports a `[ForeignKey]` that points at an alternate (non-primary) key, which isn't supported.

### Owned types

```csharp
[Owned] public class Address { public string City { get; set; } = ""; }

[ModelEntity] public partial class Customer
{
    [GenerateNavigation] internal Address _address = null!;
    public void Relocate(Address address) => Address = address;
}
```

The reference gets a property and loader but no foreign key. Owned collections (`OwnsMany`) and owned types configured only with fluent `OwnsOne` aren't supported.
